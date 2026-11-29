import AppKit
import QNotchMacCore

extension NotificationsModule {
    /// The command for this build, e.g. /Applications/QNotch.app/Contents/MacOS/QNotch notify.
    static var commandPath: String { Bundle.main.executablePath ?? "QNotch" }

    func makeSettings() -> NSView {
        let width = SettingsController.contentWidth
        let toastTitles = NotificationSettings.toastChoices.map { $0 == 0 ? L.t("notifications.settings.off") : L.p("notifications.settings.seconds", $0) }
        let toast = ActionPopUp(L.t("notifications.settings.show-a-toast-for"), items: toastTitles, selected: NotificationSettings.toastChoices.firstIndex(of: settings.toastSeconds) ?? 2) { [weak self] index in
            Analytics.setting("notifications_toast_seconds"); self?.set { $0.toastSeconds = NotificationSettings.toastChoices[index] }
        }
        let sound = ActionSwitch(L.t("notifications.settings.play-a-sound"), value: settings.sound) { [weak self] value in Analytics.setting("notifications_sound", enabled: value); self?.set { $0.sound = value } }
        let errors = ActionSwitch(L.t("notifications.settings.open-the-panel-on-errors"), value: settings.openOnError) { [weak self] value in Analytics.setting("notifications_open_on_error", enabled: value); self?.set { $0.openOnError = value } }
        let quiet = ActionSwitch(L.t("notifications.settings.quiet-during-calls"), value: settings.quietDuringCalls) { [weak self] value in Analytics.setting("notifications_quiet_during_calls", enabled: value); self?.set { $0.quietDuringCalls = value } }
        let keep = ActionPopUp(L.t("notifications.settings.keep-history-for"), items: NotificationSettings.retentionChoices.map { L.p("notifications.settings.days", $0) },
                               selected: NotificationSettings.retentionChoices.firstIndex(of: settings.retentionDays) ?? 2) { [weak self] index in
            Analytics.setting("notifications_retention_days"); self?.set { $0.retentionDays = NotificationSettings.retentionChoices[index] }
        }
        let test = actionButton(L.t("notifications.settings.send-test")) { [weak self] in self?.sendTest() }
        var quietDetail = L.t("notifications.settings.while-an-app-uses-the-microphone.hint")
        if !quietStatus.isEmpty { quietDetail += " " + quietStatus }
        let behavior = settingsGroup([
            settingsRow(L.t("notifications.settings.mute-notifications"), detail: L.t("notifications.settings.until-you-unmute-including-after-a.hint"), control: makeSettingsMuteButton(), width: width),
            settingsRow(L.t("notifications.settings.show-a-toast-for"), detail: L.t("notifications.settings.beside-the-notch-notifications-waiting-for.hint"), control: toast, width: width),
            settingsRow(L.t("notifications.settings.play-a-sound"), detail: L.t("notifications.settings.play-a-sound.hint"), control: sound, width: width),
            settingsRow(L.t("notifications.settings.open-the-panel-on-errors"), detail: L.t("notifications.settings.an-error-level-notification-opens-the.hint"), control: errors, width: width),
            settingsRow(L.t("notifications.settings.quiet-during-calls"), detail: quietDetail, control: quiet, width: width),
            settingsRow(L.t("notifications.settings.keep-history-for"), detail: L.t("notifications.settings.at-most-500-notifications.hint"), control: keep, width: width),
            settingsRow(L.t("notifications.settings.try-it"), control: test, width: width)
        ], width: width)

        let command = "\(Self.commandPath) notify \"Build done\""
        let copyCommand = actionButton(L.t("notifications.settings.copy")) {
            NSPasteboard.general.clearContents()
            NSPasteboard.general.setString("\"\(Self.commandPath)\" notify", forType: .string)
        }
        let commandLabel = label(command, size: 11, color: .secondaryLabelColor)
        commandLabel.font = .monospacedSystemFont(ofSize: 11, weight: .regular)
        commandLabel.isSelectable = true
        commandLabel.preferredMaxLayoutWidth = width - 120
        let cli = settingsGroup([
            settingsRow(L.t("notifications.settings.command"), detail: L.t("notifications.settings.command.hint"), control: copyCommand, width: width),
            wrap(commandLabel, width: width),
            settingsRow(L.t("notifications.settings.socket"), detail: "\(socketStatus). \(socketPath)", width: width)
        ], header: L.t("notifications.settings.command-line"), width: width)

        let http = ActionSwitch(L.t("notifications.settings.accept-http-requests"), value: settings.httpEnabled) { [weak self] value in Analytics.setting("notifications_http_enabled", enabled: value); self?.set { $0.httpEnabled = value } }
        let port = NSTextField(string: "\(settings.httpPort)")
        port.alignment = .right
        port.widthAnchor.constraint(equalToConstant: 70).isActive = true
        port.setAccessibilityLabel(L.t("notifications.settings.port"))
        port.onAction { [weak self, weak port] in
            guard let self, let port else { return }
            guard let value = Int(port.stringValue), (1024...65535).contains(value) else { port.stringValue = "\(self.settings.httpPort)"; NSSound.beep(); return }
            Analytics.setting("notifications_http_port"); self.set { $0.httpPort = value }
        }
        let tokenPreview = line("••••••", size: 12, color: .secondaryLabelColor)
        let show = actionButton(L.t("notifications.settings.show")) { [weak self, weak tokenPreview] in
            Analytics.record("notifications", "reveal_token")
            guard let self else { return }
            tokenPreview?.stringValue = String(self.currentToken().prefix(6)) + "…"
        }
        let copyToken = actionButton(L.t("notifications.settings.copy")) { [weak self] in
            Analytics.record("notifications", "copy_token")
            guard let self else { return }
            NSPasteboard.general.clearContents()
            NSPasteboard.general.setString(self.currentToken(), forType: .string)
        }
        let renew = actionButton(L.t("notifications.settings.new-token")) { [weak self] in
            self?.renewToken()
            tokenPreview.stringValue = "••••••"
        }
        let example = label("curl -H \"Authorization: Bearer $TOKEN\" -d '{\"title\":\"Hi\"}' http://127.0.0.1:\(settings.httpPort)/notify", size: 11, color: .secondaryLabelColor)
        example.font = .monospacedSystemFont(ofSize: 11, weight: .regular)
        example.isSelectable = true
        example.preferredMaxLayoutWidth = width - 30
        let local = settingsGroup([
            settingsRow(L.t("notifications.settings.accept-http-requests"), detail: L.t("notifications.settings.on-127-0-0-1-only-requests.hint", httpStatus), control: http, width: width),
            settingsRow(L.t("notifications.settings.port"), detail: L.t("notifications.settings.port.hint"), control: port, width: width),
            settingsRow(L.t("notifications.settings.token"), detail: L.t("notifications.settings.kept-in-your-keychain.hint"), control: row([tokenPreview, show, copyToken, renew], spacing: 4), width: width),
            wrap(example, width: width)
        ], header: L.t("notifications.settings.local-http"), width: width)

        let apps = Array(Set(items.map(\.app) + settings.mutedApps)).sorted { $0.localizedCaseInsensitiveCompare($1) == .orderedAscending }
        let appRows: [NSView] = apps.isEmpty ? [settingsRow(L.t("notifications.settings.no-senders-yet"), detail: L.t("notifications.settings.no-senders-yet.hint"), width: width)] : apps.map { app in
            let toggle = ActionSwitch(app, value: !settings.isMuted(app)) { [weak self] value in
                self?.set { settings in
                    settings.mutedApps.removeAll { $0.caseInsensitiveCompare(app) == .orderedSame }
                    if !value { settings.mutedApps.append(app) }
                }
            }
            return settingsRow(app, control: toggle, width: width)
        }
        let mute = settingsGroup(appRows, header: L.t("notifications.settings.apps"), footer: L.t("notifications.settings.a-muted-app-still-goes-into"), width: width)
        return column([behavior, cli, local, mute], spacing: 22)
    }

    private func wrap(_ view: NSView, width: CGFloat) -> NSView {
        let container = NSView()
        embed(view, in: container, inset: NSEdgeInsets(top: 4, left: 14, bottom: 10, right: 14), fill: true)
        return container
    }
}
