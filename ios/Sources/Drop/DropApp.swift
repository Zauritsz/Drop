#if os(iOS)
import SwiftUI

@main
struct DropApp: App {
    @StateObject private var model = Model()
    @Environment(\.scenePhase) private var phase
    var body: some Scene {
        WindowGroup { MainView().environmentObject(model).preferredColorScheme(.dark).tint(Color.light) }
            .onChange(of: phase, initial: true) { _, now in
                if now == .active { model.wake() } else if now == .background { model.sleep() }
            }
    }
}
#endif
