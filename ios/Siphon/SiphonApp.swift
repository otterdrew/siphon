import SwiftUI

@main
struct SiphonApp: App {
    @StateObject private var model = AppModel()
    var body: some Scene {
        WindowGroup {
            #if DEBUG
            RootView(tab: Int(ProcessInfo.processInfo.environment["SIPHON_TAB"] ?? "") ?? 0).environmentObject(model).task { await SelfTest.run(model) }
            #else
            RootView().environmentObject(model)
            #endif
        }
    }
}
