import AppKit
import QNotchMacCore

/// Search has no providers of its own: it queries enabled modules' in-memory sources on demand.
/// Its contributions disappear through the same lifecycle as every other native module.
final class SearchModule: NotchModule {
    func initialize(_ context: ModuleContext) {
        let registries = context.registries
        registries.tabs.register(ViewContribution(id: "search", title: L.t("search.name"), order: 0, symbol: "magnifyingglass") { [weak registries] in
            SearchView { [weak registries] query in
                registries?.searchSources.items.flatMap { Array($0.find(query).prefix(5)) } ?? []
            }
        })
        context.shortcuts.add("search", title: L.t("search.open-search"), hint: L.t("search.opens-the-search-tab-with-the"),
                              gesture: "ctrl+opt+f", order: 20) { [weak shell = context.shell] in
            shell?.summonSearch()
        }
    }

    func setVisibility(panel: Bool, activeTab: String) {}
    func systemDidWake() {}
    func stop() {}
}
