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
        GeometryReader { g in
            VStack(spacing: 0) {
                Falling(flight: m.flight, height: g.size.height + 120, landed: m.settle) {
                    Button { m.pressBall() } label: { drop }.buttonStyle(Press()).disabled(m.busy)
                }.frame(maxWidth: .infinity, maxHeight: .infinity).padding(.horizontal, 60).padding(.vertical, 16).zIndex(1)
                words.frame(minHeight: 118, alignment: .top).padding(.horizontal, 24)
                if !m.busy && !m.peers.isEmpty { computers }
                Button { m.refresh(); showInbox = true } label: {
                    Label(m.inbox.isEmpty ? "Received files" : "Received files (\(m.inbox.count))", systemImage: "folder").frame(maxWidth: .infinity, minHeight: 50)
                }.background(Color.raised, in: .rect(cornerRadius: 14)).padding(.horizontal, 24).padding(.bottom, 12)
            }.frame(width: g.size.width, height: g.size.height).animation(.spring(duration: 0.45), value: m.peers)
        }
        .background(Color.ground.ignoresSafeArea())
        .foregroundStyle(Color.ink)
        .confirmationDialog("What do you want to send?", isPresented: $m.choosing, titleVisibility: .visible) { Button("Photos and videos") { pickPhotos = true }; Button("Files") { pickFiles = true } }
        .photosPicker(isPresented: $pickPhotos, selection: $photos, maxSelectionCount: 200, preferredItemEncoding: .current)
        .onChange(of: photos) { _, p in photos = []; Task { await m.take(photos: p) } }
        .fileImporter(isPresented: $pickFiles, allowedContentTypes: [.item], allowsMultipleSelection: true) { if case .success(let u) = $0 { m.take(files: u) } }
        .sheet(item: $m.question, onDismiss: {}) { q in AskView(offer: q.offer).presentationDetents([.medium]).interactiveDismissDisabled().presentationBackground(Color.panel) }
        .sheet(isPresented: $showInbox) { InboxView() }
        .alert("This phone's name", isPresented: $naming) { TextField("Name", text: $newName); Button("Save") { m.rename(newName) }; Button("Cancel", role: .cancel) {} } message: { Text("Computers see this name.") }
    }

    private var drop: some View {
        switch m.ball {
        case .idle: DropView(title: "Drop", sub: "Choose files", level: 0.835)
        case .ready(let n): DropView(title: count(n), sub: "Add more", level: 0.835)
        case .waiting: DropView(title: "", sub: "", level: nil)
        case .moving: DropView(title: "", sub: "", level: m.progress)
        case .done: DropView(title: "\u{2713}", sub: m.flight?.arriving == true ? "Got it" : "Sent", level: 1)
        }
    }

    /// Every computer that has Drop open gets a row.
    private var computers: some View {
        ScrollView {
            VStack(spacing: 8) {
                ForEach(m.peers) { p in
                    Button { m.press(p) } label: {
                        HStack(spacing: 14) {
                            Image(systemName: "laptopcomputer").font(.title3).foregroundStyle(Color.light)
                            Text(p.name).font(.body.weight(.semibold)).lineLimit(1).truncationMode(.middle)
                            Spacer(minLength: 8)
                            Text("Send").font(.subheadline.weight(.semibold)).foregroundStyle(Color.onWarm).padding(.horizontal, 18).padding(.vertical, 9).background(Color.warm, in: .rect(cornerRadius: 11))
                        }.padding(.leading, 18).padding(.trailing, 14).frame(minHeight: 62).background(Color.raised, in: .rect(cornerRadius: 16))
                    }.buttonStyle(Press()).accessibilityLabel("Send to \(p.name)")
                }
            }.padding(.horizontal, 24)
        }.scrollBounceBehavior(.basedOnSize).frame(height: min(CGFloat(m.peers.count) * 70 - 8, 202)).padding(.bottom, 12).transition(.opacity)
    }

    private static let heading = Font.system(.title3, design: .rounded).weight(.bold)
    @ViewBuilder private var words: some View {
        VStack(spacing: 5) {
            if m.ball == .moving { Text("\(Int(m.progress * 100))%").font(.system(size: 54, weight: .bold, design: .rounded)).monospacedDigit() }
            if let n = m.note {
                Text(n.text).font(Self.heading).multilineTextAlignment(.center); if !n.hint.isEmpty { Text(n.hint).font(.subheadline).foregroundStyle(Color.soft).multilineTextAlignment(.center).monospacedDigit() }
            } else if !m.files.isEmpty {
                Text(m.files.count == 1 ? m.files[0].lastPathComponent : "\(count(m.files.count)) ready").font(Self.heading).lineLimit(1).truncationMode(.middle)
                Text(m.peers.isEmpty ? "No computer found yet." : "Now tap a computer.").font(.subheadline).foregroundStyle(Color.soft)
            } else {
                Text(m.peers.isEmpty ? "Looking for computers" : "Choose files, then a computer").font(Self.heading)
                if m.peers.isEmpty { Text("Open Drop on a computer on the same Wi-Fi.").font(.subheadline).foregroundStyle(Color.soft) }
            }
            if let c = m.cancel { quiet("Cancel") { c.stop() } }
            else if m.ball == .done || !m.files.isEmpty { quiet("Clear") { m.clear() } }
            else if !m.busy { quiet("Computers see “\(m.name)”") { newName = m.name; naming = true } }
        }.accessibilityElement(children: .contain)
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
            Spacer(minLength: 0)
            Button { m.accept() } label: { Text("Accept").font(.headline).frame(maxWidth: .infinity, minHeight: 52).foregroundStyle(Color.onWarm) }.background(Color.warm, in: .rect(cornerRadius: 14))
            Button { m.decline() } label: { Text("Decline").font(.headline).frame(maxWidth: .infinity, minHeight: 52) }.background(Color.raised, in: .rect(cornerRadius: 14))
        }.foregroundStyle(Color.ink).padding(.horizontal, 24).padding(.bottom, 16)
    }
}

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
