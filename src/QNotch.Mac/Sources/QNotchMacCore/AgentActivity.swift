import Foundation

/// What a working session is doing, for its row in the Agents tab (spec/agents.md). The hook sends the tool's name with one short
/// text about it (`subject`); the app turns both into a line (`text`).
public enum AgentActivity {
    /// The one text a tool's activity needs besides its name: the file's name, or the description the agent wrote.
    static func subject(tool: String, input: [String: Any]) -> String? {
        switch tool {
        case "Read", "Edit", "MultiEdit", "Write": return fileName(input["file_path"])
        case "NotebookEdit": return fileName(input["notebook_path"])
        case "Bash", "PowerShell", "Agent", "Task": return clean(input["description"])
        default: return nil
        }
    }

    /// The activity in the interface language, or nil for a tool that sets none.
    static func text(tool: String, subject: String?) -> String? {
        switch tool {
        case "AskUserQuestion", "TodoWrite": return nil
        case "Read": return subject.map { L.t("agents.activity.reading", $0) } ?? using(tool)
        case "Edit", "MultiEdit", "Write", "NotebookEdit": return subject.map { L.t("agents.activity.editing", $0) } ?? using(tool)
        case "Grep", "Glob": return L.t("agents.activity.searching")
        case "WebSearch", "WebFetch": return L.t("agents.activity.web")
        case "Bash", "PowerShell": return subject ?? L.t("agents.activity.command")
        case "Agent", "Task": return subject ?? L.t("agents.activity.subagent")
        default: return using(tool)
        }
    }

    /// "mcp__github__create_issue" is named by its server, any other tool by its own name.
    private static func using(_ tool: String) -> String {
        let parts = tool.hasPrefix("mcp__") ? tool.components(separatedBy: "__") : []
        return L.t("agents.activity.tool", parts.count > 2 && !parts[1].isEmpty ? parts[1] : tool)
    }

    /// The part after the last slash of either kind: an agent on this Mac can work on Windows paths.
    private static func fileName(_ path: Any?) -> String? {
        guard let path = path as? String else { return nil }
        let start = path.lastIndex { $0 == "/" || $0 == "\\" }.map(path.index(after:)) ?? path.startIndex
        return clean(String(path[start...]))
    }

    /// Text the agent wrote, on one line and at most 80 characters as a reader counts them; nil when there is none or only spaces.
    static func clean(_ value: Any?) -> String? {
        guard let text = value as? String, text.contains(where: { !$0.isWhitespace }) else { return nil }
        let line = String(text.prefix(81).map { $0.isNewline ? " " : $0 })
        return line.count > 80 ? line.prefix(80) + "…" : line
    }
}

/// An agent's plan (Claude Code's `TodoWrite`), as far as a row needs it.
public struct AgentPlan: Codable, Equatable {
    public var total: Int
    public var completed: Int
    /// The text of the first item in progress.
    public var current: String?

    public init(total: Int, completed: Int, current: String? = nil) {
        self.total = total; self.completed = completed; self.current = current
    }

    /// `todos` is the whole list each time. Anything that is not a list counts as an empty one, which removes the plan.
    init(todos: Any?) {
        let list = todos as? [Any] ?? []
        let items = list.compactMap { $0 as? [String: Any] }
        let doing = items.first { $0["status"] as? String == "in_progress" }
        self.init(total: list.count, completed: items.filter { $0["status"] as? String == "completed" }.count,
                  current: AgentActivity.clean(doing?["activeForm"]) ?? AgentActivity.clean(doing?["content"]))
    }

    /// "Step 2 of 5"; nil for a single item and once all are completed.
    var step: String? { total >= 2 && completed < total ? L.t("agents.step-of", completed + 1, total) : nil }
}
