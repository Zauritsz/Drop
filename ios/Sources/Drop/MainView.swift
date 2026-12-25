#if os(iOS)
import DropCore
import PhotosUI
import SwiftUI

struct MainView: View {
    @EnvironmentObject var m: Model
    @State private var photos: [PhotosPickerItem] = []
    @State private var pickPhotos = false
    @State private var pickFiles = false
    @State private var showInbox = false
    @State private var naming = false
    @State private var newName = ""

    var body: some View {
        ZStack {
            PondView().ignoresSafeArea()
            VStack(spacing: 0) {
                words.padding(.horizontal, 28).padding(.top, 10)
                Spacer(minLength: 0).allowsHitTesting(false)
                Button { m.refresh(); showInbox = true } label: {
                    Label { Text(m.inbox.isEmpty ? "Received files" : "Received files (\(m.inbox.count))") } icon: { Image(systemName: "folder").foregroundStyle(Color.light) }.font(.subheadline.weight(.semibold)).frame(minWidth: 160, minHeight: 48).contentShape(.rect)
                }.buttonStyle(Press()).padding(.bottom, 8)
            }.shadow(color: .black.opacity(0.55), radius: 2, y: 1)
        }
        .foregroundStyle(Color.ink)
        .confirmationDialog("What do you want to send?", isPresented: $m.choosing, titleVisibility: .visible) { Button("Photos and videos") { pickPhotos = true }; Button("Files") { pickFiles = true } }
        .photosPicker(isPresented: $pickPhotos, selection: $photos, maxSelectionCount: 200, preferredItemEncoding: .current)
        .onChange(of: photos) { _, p in photos = []; Task { await m.take(photos: p) } }
        .fileImporter(isPresented: $pickFiles, allowedContentTypes: [.item], allowsMultipleSelection: true) { if case .success(let u) = $0 { m.take(files: u) } }
        .sheet(item: $m.question, onDismiss: {}) { q in AskView(offer: q.offer).presentationDetents([.medium]).interactiveDismissDisabled().presentationBackground(Color.panel) }
        .sheet(item: $m.compare) { c in CompareView(ask: c).presentationDetents([.medium]).interactiveDismissDisabled().presentationBackground(Color.panel) }
        .sheet(isPresented: $showInbox) { InboxView() }
        .alert("This phone's name", isPresented: $naming) { TextField("Name", text: $newName); Button("Save") { m.rename(newName) }; Button("Cancel", role: .cancel) {} } message: { Text("Computers see this name.") }
    }

    /// What is going on, in one quiet line.
    private var words: some View {
        VStack(spacing: 3) {
            if let n = m.note { line(n.text, m.receiving ? "\(Int(m.progress * 100))%, \(n.hint)" : n.hint) }
            else if !m.files.isEmpty { line(m.files.count == 1 ? m.files[0].lastPathComponent : "\(count(m.files.count)) ready", m.peers.isEmpty ? "No computer found yet. Open Drop on one." : "Now tap where it should go.") }
            else if m.peers.isEmpty { line("Looking for computers", "Open Drop on a computer on the same Wi-Fi.") }
            else { line("What would you like to send?", "Tap the drop.") }
            if let c = m.cancel { quiet("Cancel") { c.stop() } }
            else if m.ball == .done || !m.files.isEmpty { quiet("Clear") { m.clear() } }
            else if !m.busy { quiet("Computers see “\(m.name)”") { newName = m.name; naming = true } }
        }.accessibilityElement(children: .contain)
    }
    @ViewBuilder private func line(_ a: String, _ b: String) -> some View {
        Text(a).font(.headline).lineLimit(2).truncationMode(.middle).multilineTextAlignment(.center)
        if !b.isEmpty { Text(b).font(.subheadline).foregroundStyle(Color.soft).multilineTextAlignment(.center).monospacedDigit() }
    }
    private func quiet(_ t: String, _ f: @escaping () -> Void) -> some View { Button(t, action: f).font(.subheadline.weight(.semibold)).foregroundStyle(Color.light).frame(minHeight: 44) }
}

struct Press: ButtonStyle {
    @Environment(\.accessibilityReduceMotion) private var still
    func makeBody(configuration c: Configuration) -> some View { c.label.scaleEffect(c.isPressed && !still ? 0.95 : 1).brightness(c.isPressed ? 0.06 : 0).animation(.spring(duration: 0.25), value: c.isPressed) }
}

struct AskView: View {
    @EnvironmentObject var m: Model
    let offer: Offer
    var body: some View {
        VStack(spacing: 14) {
            Text("\(offer.from) wants to send you \(offer.files.count == 1 ? "a file" : "\(offer.files.count) files")").font(.system(.title2, design: .rounded).bold()).multilineTextAlignment(.center).padding(.top, 30)
            VStack(spacing: 4) {
                ForEach(Array(offer.files.prefix(3).enumerated()), id: \.offset) { _, f in Text(f.name).lineLimit(1).truncationMode(.middle) }
                Text((offer.files.count > 3 ? "and \(offer.files.count - 3) more, " : "") + size(offer.total)).foregroundStyle(Color.soft)
            }
            if let c = offer.code { CodeView(code: c, note: stranger(offer.from, offer.changed) + "Accept only if \(offer.from) shows the same code.") }
            Spacer(minLength: 0)
            Button { m.accept() } label: { Text("Accept").font(.headline).frame(maxWidth: .infinity, minHeight: 52).foregroundStyle(Color.onWarm) }.background(Color.warm, in: .rect(cornerRadius: 14))
            Button { m.decline() } label: { Text("Decline").font(.headline).frame(maxWidth: .infinity, minHeight: 52) }.background(Color.raised, in: .rect(cornerRadius: 14))
        }.foregroundStyle(Color.ink).padding(.horizontal, 24).padding(.bottom, 16)
    }
}

/// The two haven't met. Nothing leaves the phone before the person says the codes are the same.
struct CompareView: View {
    @EnvironmentObject var m: Model
    let ask: Compare
    var body: some View {
        VStack(spacing: 14) {
            Text("Does \(ask.name) show this code?").font(.system(.title2, design: .rounded).bold()).multilineTextAlignment(.center).padding(.top, 30)
            CodeView(code: ask.code, note: stranger(ask.name, ask.changed) + "If the codes differ, someone else is answering. You only do this once.")
            Spacer(minLength: 0)
            Button { m.same(true) } label: { Text("Yes, the same").font(.headline).frame(maxWidth: .infinity, minHeight: 52).foregroundStyle(Color.onWarm) }.background(Color.warm, in: .rect(cornerRadius: 14))
            Button { m.same(false) } label: { Text("No").font(.headline).frame(maxWidth: .infinity, minHeight: 52) }.background(Color.raised, in: .rect(cornerRadius: 14))
        }.foregroundStyle(Color.ink).padding(.horizontal, 24).padding(.bottom, 16)
    }
}

struct CodeView: View {
    let code: String, note: String
    var body: some View {
        VStack(spacing: 6) {
            Text(code).font(.system(size: 42, weight: .bold, design: .rounded).monospacedDigit()).accessibilityLabel(code.map { String($0) }.joined(separator: " "))
            Text(note).font(.subheadline).foregroundStyle(Color.soft).multilineTextAlignment(.center).fixedSize(horizontal: false, vertical: true)
        }
    }
}
func stranger(_ name: String, _ changed: Bool) -> String { changed ? "This is not the \(name) you used before, or Drop was installed again there. " : "" }

struct InboxView: View {
    @EnvironmentObject var m: Model
    @Environment(\.dismiss) private var dismiss
    var body: some View {
        NavigationStack {
            List {
                ForEach(m.inbox, id: \.self) { u in
                    ShareLink(item: u) { HStack { Text(u.lastPathComponent).lineLimit(1).truncationMode(.middle).foregroundStyle(Color.ink); Spacer(); Text(size(Int64((try? u.resourceValues(forKeys: [.fileSizeKey]).fileSize) ?? 0))).foregroundStyle(Color.soft).font(.subheadline); Image(systemName: "square.and.arrow.up") } }
                        .listRowBackground(Color.raised)
                }.onDelete { $0.map { m.inbox[$0] }.forEach(m.delete) }
            }
            .scrollContentBackground(.hidden).background(Color.panel)
            .overlay { if m.inbox.isEmpty { ContentUnavailableView("Nothing received yet", systemImage: "folder", description: Text("Files a computer sends you show up here and in the Files app, under Drop.")) } }
            .navigationTitle("Received files").navigationBarTitleDisplayMode(.inline).toolbar { Button("Done") { dismiss() } }
        }
    }
}
#endif
