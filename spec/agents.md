# Agents: what a session is doing

Status: contract for both apps. What a platform does not do yet is under [Known gaps](#known-gaps).

The Agents feature lists Claude Code and Codex sessions as working, needs you, done or ready, from the hooks those agents run and from T3 Code. This file defines one addition that both apps show the same way: while a session works, its row also says what it is doing, and which step of its plan it is on when it has one. Everything else about the feature stays as each app has it.

Wording follows [UI conventions](ui-conventions.md) and [Interface language](localization.md).

## Where it shows

A session row's second line is a list of parts joined with " · ": the app or agent, the project folder, then the status ("Working for 6m"). While the session is **working**, up to two parts go in just before the status:

1. the **step**, "Step 2 of 5", when the session has a plan (see [Plan](#plan));
2. the **activity**, what the session is doing now (see [Activity](#activity)).

"api · Step 2 of 5 · Updating the parser · Working for 6m", or without a plan "api · Editing Parser.cs · Working for 6m".

- A session that needs you, is done or is ready shows neither part.
- The line stays one line and is cut at its end, as today.
- The row's accessibility text has the line as shown.
- The collapsed `{surface}` ("3 working"), the peeks, the sounds, the command line and consumer output and analytics do not change, and never carry these texts.
- A new activity or step redraws the Agents tab only while it shows. Nothing is added to what runs while the panel is closed beyond keeping the newest values.
- T3 Code rows get both parts too, when the hooks of the agent they run reach QNotch.
- Search results for sessions keep the line they had.

## Activity

The activity comes from the agent's `PreToolUse` hook: the tool's name (`tool_name`) and its input (`tool_input`).

| Tool | Activity |
| --- | --- |
| `Read` | "Reading {0}", `{0}` the file's name: the part of `file_path` after its last `/` or `\` |
| `Edit`, `MultiEdit`, `Write` | "Editing {0}", the file's name from `file_path` |
| `NotebookEdit` | "Editing {0}", the file's name from `notebook_path` |
| `Grep`, `Glob` | "Searching the project" |
| `WebSearch`, `WebFetch` | "Browsing the web" |
| `Bash`, `PowerShell` | `tool_input.description` as the agent wrote it, when it is a text that is not empty. Otherwise "Running a command" |
| `Agent`, `Task` | `tool_input.description` as the agent wrote it, when it is a text that is not empty. Otherwise "Running a subagent" |
| A name that starts with `mcp__` | "Using {0}", `{0}` the server: the text between the first and the second `__` |
| Any other tool | "Using {0}", `{0}` the tool's name |

- `AskUserQuestion` and `TodoWrite` set no activity: the first makes the session need you, the second is the plan. The activity from the tool before stays as it was.
- A file tool whose path is missing, empty or ends in `/` or `\` falls to "Using {0}" with the tool's name. So does an `mcp__` name with no second `__`, with the whole name.
- Text the agent wrote (a description, a file name, a step) is shown as it is, never translated, with each line break turned into one space and cut to 80 characters with "…" after them. The characters are counted as a reader sees them, so an emoji is one. Text that is only spaces counts as empty. Tool and server names are not cut.
- A tool's activity stays until the next `PreToolUse` replaces it. It is forgotten when the session's turn starts (`UserPromptSubmit`), when the session leaves working, and when the session ends.
- A tool that starts while the session needs you is not kept for later.
- Subagents run in their session, so their tools set the session's activity too.

## Plan

A plan comes from Claude Code's `TodoWrite` tool, seen in the same `PreToolUse` hook. `tool_input.todos` is the whole list each time: every item has `content`, `status` (`pending`, `in_progress` or `completed`) and usually `activeForm`.

- The newest list replaces the one before. A list that is empty or not a list removes the plan.
- **Step part.** With at least two items and not all of them completed, the row shows "Step {0} of {1}": `{1}` is the number of items, `{0}` the number completed plus one. With one item, or once all are completed, there is no step part.
- **Activity from the plan.** While an item is `in_progress`, the activity is that item's text and tool activities do not replace it: the first such item's `activeForm`, or its `content` when `activeForm` is missing or empty. With no item in progress, or when that item has no text at all, the activity is the tool's as above.
- The plan belongs to the session and stays across turns. It is forgotten when the session starts or resumes (`SessionStart`), when it ends, when its row is cleared, and when a T3 Code thread moves to another agent session.

## Strings

| Identifier | English | Español | Italiano |
| --- | --- | --- | --- |
| `agents.activity.reading` | Reading {0} | Leyendo {0} | Lettura di {0} |
| `agents.activity.editing` | Editing {0} | Editando {0} | Modifica di {0} |
| `agents.activity.searching` | Searching the project | Buscando en el proyecto | Ricerca nel progetto |
| `agents.activity.web` | Browsing the web | Navegando por la web | Navigazione sul web |
| `agents.activity.command` | Running a command | Ejecutando un comando | Esecuzione di un comando |
| `agents.activity.subagent` | Running a subagent | Ejecutando un subagente | Esecuzione di un subagente |
| `agents.activity.tool` | Using {0} | Usando {0} | Uso di {0} |
| `agents.step-of` | Step {0} of {1} | Paso {0} de {1} | Passaggio {0} di {1} |

## Examples

Both apps test these as hook input. Every event is for one session that is working, in the order given.

| Events | Second line ends with |
| --- | --- |
| `PreToolUse` `Read` `{"file_path":"/code/api/src/Parser.cs"}` | "Reading Parser.cs · Working" |
| `PreToolUse` `Edit` `{"file_path":"C:\\code\\api\\Parser.cs"}` | "Editing Parser.cs · Working" |
| `PreToolUse` `Bash` `{"command":"npm test","description":"Run the tests"}` | "Run the tests · Working" |
| `PreToolUse` `Bash` `{"command":"npm test"}` | "Running a command · Working" |
| `PreToolUse` `mcp__github__create_issue` `{}` | "Using github · Working" |
| `PreToolUse` `Read` `{}` | "Using Read · Working" |
| `PreToolUse` `TodoWrite` with "Read the file" completed, "Change the file" in progress (`activeForm` "Changing the file"), "Run the tests" pending | "Step 2 of 3 · Changing the file · Working" |
| the same, then `PreToolUse` `Edit` `{"file_path":"/code/a.txt"}` | "Step 2 of 3 · Changing the file · Working" |
| `PreToolUse` `TodoWrite` with all three completed, then `PreToolUse` `Grep` `{}` | "Searching the project · Working" |
| `PreToolUse` `Read` as in the first row, then `Stop` | the done status alone |
| `PreToolUse` `Read` as in the first row, then `UserPromptSubmit` | "Working" alone |

## Known gaps

- Claude Code's `TaskCreate` and `TaskUpdate` tools and Codex's `update_plan` are not read as a plan yet. Sessions that plan with them show the tool activity alone.
- A session without a plan tool shows no step part. Claude Code 2.1.358 run without its interface (`claude -p`) has none.
- Codex names its tools differently. A Codex tool whose name is not in the table shows as "Using {0}" with that name.
