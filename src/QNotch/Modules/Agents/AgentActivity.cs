using System.Globalization;
using System.Text.Json;
using QNotch.Core;

namespace QNotch.Modules.Agents;

/// <summary>A session's to-do list as its row needs it: how many items, how many of them are completed, and the text of the one in progress ("" for none).</summary>
internal sealed record AgentPlan(int Steps, int Done, string Now)
{
    /// <summary>"Step 2 of 5", empty with one item or when all are completed.</summary>
    public string Step => Steps >= 2 && Done < Steps ? L.T("agents.step-of", Done + 1, Steps) : "";
}

/// <summary>
/// What a working session is doing, from its PreToolUse hooks (spec/agents.md). <see cref="Read"/> runs in the hook process, so it touches no
/// catalog and no WPF type and takes only small values out of the tool's input. <see cref="Text"/> turns them into the row's text in the app.
/// </summary>
internal static class AgentActivity
{
    const int MaxText = 80;

    /// <summary>The optional fields of a hook line: the file's name or the agent's description, and the plan of a TodoWrite (0 steps removes it).</summary>
    internal readonly record struct Fields(string? Detail = null, int? PlanSteps = null, int? PlanDone = null, string? PlanNow = null);

    public static Fields Read(string? tool, JsonElement e)
    {
        var input = e.ValueKind == JsonValueKind.Object && e.TryGetProperty("tool_input", out var i) ? i : default;
        return tool switch
        {
            "Read" or "Edit" or "MultiEdit" or "Write" => new(FileName(Str(input, "file_path"))),
            "NotebookEdit" => new(FileName(Str(input, "notebook_path"))),
            "Bash" or "PowerShell" or "Agent" or "Task" => new(Clean(Str(input, "description"))),
            "TodoWrite" => Plan(input),
            _ => default,
        };
    }

    static Fields Plan(JsonElement input)
    {
        if (input.ValueKind != JsonValueKind.Object || !input.TryGetProperty("todos", out var todos) || todos.ValueKind != JsonValueKind.Array) return new(PlanSteps: 0);
        var (steps, done, started) = (0, 0, false);
        string? now = null;
        foreach (var item in todos.EnumerateArray())
        {
            steps++;
            var status = Str(item, "status");
            if (status == "completed") done++;
            else if (status == "in_progress" && !started) (started, now) = (true, Clean(Str(item, "activeForm")) ?? Clean(Str(item, "content")));
        }
        return new(PlanSteps: steps, PlanDone: done, PlanNow: now);
    }

    /// <summary>The activity of a tool call. A file tool without a file, as from a hook older than the app, says the tool's name.</summary>
    public static string Text(string tool, string? detail)
    {
        detail = Clean(detail);
        return tool switch
        {
            "Read" when detail is not null => L.T("agents.activity.reading", detail),
            "Edit" or "MultiEdit" or "Write" or "NotebookEdit" when detail is not null => L.T("agents.activity.editing", detail),
            "Grep" or "Glob" => L.T("agents.activity.searching"),
            "WebSearch" or "WebFetch" => L.T("agents.activity.web"),
            "Bash" or "PowerShell" => detail ?? L.T("agents.activity.command"),
            "Agent" or "Task" => detail ?? L.T("agents.activity.subagent"),
            _ => L.T("agents.activity.tool", Server(tool) ?? tool),
        };
    }

    /// <summary>"github" of "mcp__github__create_issue", null for a name of another form.</summary>
    static string? Server(string tool)
    {
        const string prefix = "mcp__";
        if (!tool.StartsWith(prefix, StringComparison.Ordinal)) return null;
        var end = tool.IndexOf("__", prefix.Length, StringComparison.Ordinal);
        return end > prefix.Length ? tool[prefix.Length..end] : null;
    }

    static string? FileName(string? path) => path is null ? null : Clean(path[(path.LastIndexOfAny(['/', '\\']) + 1)..]);

    /// <summary>
    /// Text the agent wrote, on one line and at most 80 characters as the reader counts them, so an emoji is never cut in half. Null when there is
    /// nothing to see. Cleaning twice changes nothing: the app does it again, since any process of the user can write to the pipe.
    /// </summary>
    public static string? Clean(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var end = 0;
        for (var n = 0; n < MaxText && end < text.Length; n++) end += StringInfo.GetNextTextElementLength(text, end);
        return (end < text.Length ? text[..end] + "…" : text).ReplaceLineEndings(" ");
    }

    static string? Str(JsonElement o, string name)
    {
        if (o.ValueKind != JsonValueKind.Object || !o.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.String) return null;
        try { return v.GetString(); }
        catch (InvalidOperationException) { return null; } // half of a surrogate pair: this text is lost, the event is not
    }
}
