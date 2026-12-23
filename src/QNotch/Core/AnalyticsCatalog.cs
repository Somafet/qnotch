namespace QNotch.Core;

internal static class AnalyticsCatalog
{
    internal static readonly HashSet<string> Targets = ["about", "accent", "agents", "agents_claude", "agents_codex", "agents_show_cost", "agents_sound_done", "agents_sound_needs_you", "ai", "ai_claude", "ai_codex", "ai_refresh_minutes", "appearance", "automatic_install", "automatic_updates", "beta_updates", "calculator", "capture", "card_visibility", "clipboard", "clipboard_history", "close_delay", "color_picker", "display", "features", "files", "game_always", "game_any_fullscreen", "game_auto_detect", "game_height", "game_mode", "game_never", "game_opacity", "game_position", "game_segment", "gamemode", "general", "github", "headphones", "headphones_low_battery", "headphones_show_case", "headphones_show_connected", "hide_from_capture", "home", "hotkey", "hotkeys", "hover_delay", "hover_opens_segment", "login", "make_room_for_tabs", "media", "menu_bar_icon", "notch_visibility", "notch_position", "notes", "notifications", "notifications_http_enabled", "notifications_http_port", "notifications_open_on_error", "notifications_quiet_during_calls", "notifications_retention_days", "notifications_sound", "notifications_toast_seconds", "open_on", "pet", "pinned", "pomodoro", "profile_name", "profile_photo", "quit_back_later", "quit_in_the_way", "quit_just_trying", "quit_missing_feature", "quit_not_useful", "quit_not_working", "quit_skipped", "reduce_motion", "scheduled", "search", "sound", "sounds", "stats", "stats_battery", "stats_clock", "stats_cpu", "stats_gpu", "stats_low_battery", "stats_memory", "stats_network", "stats_power_peek", "style", "tab_visibility", "devices", "devices_address", "devices_again", "devices_clipboard", "devices_nearby", "devices_notes", "devices_receive", "devices_sharing", "taildrop", "telemetry", "terminal", "theme", "theme_collection", "theme_file", "thin_line", "timer_open_when_done", "timer_sound", "volume", "weather", "weather_show_in_pill", "weather_units"];
    /// <summary>The values of qnotch_active's <c>style</c> (spec/analytics.md).</summary>
    internal static readonly string[] Styles = [SurfaceStyles.Default, .. SurfaceStyles.BuiltIns, SurfaceStyles.LiquidId, SurfaceStyles.CustomId, "collection"];
    /// <summary>A style as qnotch_active names it: every place of a collection is <c>collection</c>. Null for anything else, which is never sent.</summary>
    internal static string? Style(string id) => SurfaceStyles.PackIds.Contains(id) ? "collection" : Styles.Contains(id) ? id : null;
    /// <summary>The values of qnotch_active's <c>pet</c> (spec/analytics.md).</summary>
    internal static readonly string[] Pets = [PetChoice.None, .. PetChoice.BuiltIns, "collection"];
    /// <summary>A pet as qnotch_active names it, as <see cref="Style"/> does.</summary>
    internal static string? Pet(string id) => SurfaceStyles.PackIds.Contains(id) ? "collection" : Pets.Contains(id) ? id : null;
    internal static bool Allows(string module, string action) => module switch
    {
        "agents" => action is "cli_hook" or "connect" or "disconnect" or "dismiss" or "show" or "stop_process",
        "ai" => action is "add_app" or "change" or "launch" or "refresh" or "remove_app" or "rename_account" or "scan" or "select_account" or "set_slot",
        "clipboard" => action is "change" or "clear" or "copy" or "pin" or "remove",
        "color_picker" => action is "copy" or "format" or "pick",
        "devices" => action is "add" or "pair" or "confirm" or "cancel_pair" or "send_files" or "send_text" or "cancel_send" or "remove" or "change",
        "files" => action is "add" or "choose_files" or "clear" or "copy_path" or "export" or "open" or "paste" or "quick_look" or "remove" or "reveal" or "reveal_received" or "select" or "select_all" or "select_none" or "share_close" or "share_copy_link" or "share_extend" or "share_open" or "share_start" or "share_stop",
        "github" => action is "cancel_connect" or "connect" or "disconnect" or "open_authorization" or "open_token_page" or "refresh" or "save" or "test_connection" or "use_token",
        "headphones" => action is "allow_bluetooth" or "open_bluetooth_settings",
        "media" => action is "next" or "play_pause" or "previous" or "seek" or "select_session",
        "notes" => action is "save",
        "notifications" => action is "change" or "clear" or "cli_notify" or "copy_token" or "dismiss" or "invoke" or "mute_app" or "renew_token" or "reveal_token" or "send_test" or "toggle_mute",
        "onboarding" => action is "back" or "change_feature" or "change_login" or "finish" or "next" or "skip",
        "pomodoro" => action is "pause" or "reset" or "set_duration" or "start" or "toggle",
        "scheduled" => action is "pause" or "refresh" or "remove" or "resume" or "reveal" or "toggle_enabled",
        "search" => action is "run_result" or "submit",
        "settings" => action is "add_app" or "change" or "change_feature" or "change_presentation" or "change_shortcut" or "change_sound" or "choose" or "choose_photo" or "choose_sound" or "disconnect" or "exit" or "import_style" or "install" or "keep" or "notes" or "open_login_items" or "pick" or "play" or "preview_sound" or "remove_photo" or "reset_positions" or "reset_shortcut" or "reset_sound" or "select_section" or "setup_apply" or "setup_check" or "setup_export" or "tour" or "turn_off" or "x",
        "shell" => action is "change_card_visibility" or "check_updates" or "close_panel" or "game_mode" or "install_update" or "move_notch" or "open_panel" or "open_release_notes" or "open_settings" or "quit" or "quit_reason" or "reorder_cards" or "reorder_tabs" or "resize_card" or "restart" or "select_tab" or "show_drop_screen" or "toggle_edit" or "toggle_pin",
        "shortcuts" => action is "gamemode" or "toggle",
        "terminal" => action is "copy" or "paste" or "restart" or "submit",
        "volume" => action is "set_volume" or "toggle_mute",
        "weather" => action is "change" or "open_forecast" or "refresh" or "search" or "select_place",
        _ => false,
    };
}
