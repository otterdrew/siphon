import QuickLook
import SwiftUI
import UniformTypeIdentifiers

extension Color {
    static let ink = Color(red: 0.027, green: 0.031, blue: 0.063), card = Color(red: 0.071, green: 0.082, blue: 0.149)
    static let aqua = Color(red: 0.369, green: 0.941, blue: 0.824), violet = Color(red: 0.545, green: 0.486, blue: 1), soft = Color(red: 0.6, green: 0.62, blue: 0.74)
    static let warn = Color(red: 0.95, green: 0.55, blue: 0.5)
}
let brand = LinearGradient(colors: [.aqua, .violet], startPoint: .leading, endPoint: .trailing)

struct Backdrop: View {
    var body: some View {
        ZStack {
            Color.ink
            RadialGradient(colors: [.aqua.opacity(0.16), .clear], center: UnitPoint(x: 0, y: 0.3), startRadius: 0, endRadius: 320)
            RadialGradient(colors: [.violet.opacity(0.2), .clear], center: UnitPoint(x: 1, y: 0.12), startRadius: 0, endRadius: 360)
        }.ignoresSafeArea()
    }
}

struct Card<Content: View>: View {
    var glow = false
    @ViewBuilder var content: Content
    var body: some View {
        content.padding(16).frame(maxWidth: .infinity, alignment: .leading)
            .background(Color.card.opacity(0.85), in: RoundedRectangle(cornerRadius: 22, style: .continuous))
            .overlay(RoundedRectangle(cornerRadius: 22, style: .continuous).strokeBorder(glow ? AnyShapeStyle(brand.opacity(0.7)) : AnyShapeStyle(Color.white.opacity(0.07))))
    }
}

struct Chip: ViewModifier {
    func body(content: Content) -> some View {
        content.font(.subheadline.weight(.medium)).foregroundStyle(.white).padding(.horizontal, 14).frame(height: 38)
            .background(Color.white.opacity(0.07), in: Capsule()).overlay(Capsule().strokeBorder(Color.white.opacity(0.08)))
    }
}

struct RootView: View {
    @EnvironmentObject var model: AppModel
    @State var tab = 0
    var body: some View {
        TabView(selection: $tab) {
            DownloadView().tabItem { Label("Download", systemImage: "arrow.down.circle.fill") }.tag(0)
            LibraryView().tabItem { Label("Library", systemImage: "square.stack.fill") }.tag(1)
            SettingsView().tabItem { Label("Settings", systemImage: "slider.horizontal.3") }.tag(2)
        }
        .tint(.aqua).preferredColorScheme(.dark)
        .onOpenURL { url in
            // siphon://download?url=https://… (used by the Share sheet shortcut)
            let parts = URLComponents(url: url, resolvingAgainstBaseURL: false)
            if let link = parts?.queryItems?.first(where: { $0.name == "url" })?.value { tab = 0; model.add(link) }
        }
    }
}

struct DownloadView: View {
    @EnvironmentObject var model: AppModel
    @State private var text = ""
    @FocusState private var typing: Bool

    var body: some View {
        ZStack {
            Backdrop()
            ScrollView {
                VStack(spacing: 18) {
                    if let release = model.release { UpdateBanner(release: release) }
                    VStack(spacing: 8) {
                        Text("Grab anything.").font(.system(size: 38, weight: .bold, design: .rounded))
                            .foregroundStyle(LinearGradient(colors: [.white, Color(red: 0.78, green: 0.79, blue: 0.95)], startPoint: .top, endPoint: .bottom))
                        Text("Paste a link from YouTube, TikTok, X, Instagram, SoundCloud and 1,800+ other sites.").font(.subheadline).foregroundStyle(Color.soft).multilineTextAlignment(.center)
                    }.padding(.top, 26).padding(.horizontal, 12)
                    entry
                    if !model.note.isEmpty { Text(model.note).font(.footnote).foregroundStyle(Color.warn).multilineTextAlignment(.center) }
                    if model.engineFailed { Text(model.engine).font(.footnote).foregroundStyle(Color.warn) }
                    ForEach(model.items.prefix(12)) { ItemRow(item: $0) }
                    if model.items.isEmpty {
                        Text("Your downloads will land here.").font(.footnote).foregroundStyle(Color.soft).frame(maxWidth: .infinity, minHeight: 90)
                            .overlay(RoundedRectangle(cornerRadius: 22).strokeBorder(Color.white.opacity(0.1), style: StrokeStyle(lineWidth: 1, dash: [5, 5])))
                    }
                }.padding(.horizontal, 18).padding(.bottom, 24).frame(maxWidth: 640).frame(maxWidth: .infinity)
            }.scrollDismissesKeyboard(.immediately)
        }
    }

    private var entry: some View {
        Card(glow: true) {
            VStack(alignment: .leading, spacing: 14) {
                TextField("Paste or type a link", text: $text, axis: .vertical).lineLimit(1...4).font(.body).focused($typing)
                    .keyboardType(.URL).textInputAutocapitalization(.never).autocorrectionDisabled().submitLabel(.go)
                    .onChange(of: text) { value in if value.contains("\n") { text = value.replacingOccurrences(of: "\n", with: " "); go() } }
                HStack(spacing: 8) {
                    PasteButton(payloadType: String.self) { strings in Task { @MainActor in model.add(strings.joined(separator: " ")) } }
                        .labelStyle(.titleAndIcon).buttonBorderShape(.capsule).tint(Color(red: 0.37, green: 0.31, blue: 0.82))
                    Menu {
                        Picker("Save as", selection: $model.want) { ForEach(Want.allCases) { Label($0.name, systemImage: $0.icon).tag($0) } }
                    } label: { HStack(spacing: 6) { Text(model.want.short); Image(systemName: "chevron.down").font(.caption2) }.modifier(Chip()) }
                    if model.want == .auto || model.want == .video {
                        Menu {
                            Picker("Quality", selection: $model.cap) { ForEach(AppModel.caps, id: \.value) { Text($0.name).tag($0.value) } }
                        } label: { HStack(spacing: 6) { Text(AppModel.caps.first { $0.value == model.cap }?.name ?? "Best"); Image(systemName: "chevron.down").font(.caption2) }.modifier(Chip()) }
                    }
                    Spacer(minLength: 0)
                    Button(action: go) {
                        Image(systemName: "arrow.down").font(.headline.weight(.bold)).foregroundStyle(.white).frame(width: 42, height: 42).background(brand, in: Circle())
                    }.accessibilityLabel("Download").disabled(text.isEmpty).opacity(text.isEmpty ? 0.45 : 1)
                }
            }
        }
    }

    private func go() { let t = text; text = ""; typing = false; model.add(t) }
}

struct UpdateBanner: View {
    @EnvironmentObject var model: AppModel
    @Environment(\.openURL) private var open
    let release: Release
    var body: some View {
        Card(glow: true) {
            VStack(alignment: .leading, spacing: 10) {
                Text("Siphon \(release.version) is out").font(.headline)
                Text("You have \(AppModel.version). Update it in AltStore or SideStore, or install the new file the way you installed this one. Your downloads stay.").font(.footnote).foregroundStyle(Color.soft)
                HStack { Button("Open the download page") { open(release.page) }.buttonStyle(.borderedProminent).tint(.violet); Button("Later") { model.later() }.buttonStyle(.bordered).tint(.soft) }.buttonBorderShape(.capsule)
            }
        }
    }
}

struct Thumb: View {
    let item: Item
    var body: some View {
        ZStack {
            Color.white.opacity(0.05)
            Image(systemName: item.kind == "audio" ? "music.note" : item.kind == "image" ? "photo" : item.kind == "file" ? "doc" : "film").foregroundStyle(Color.soft)
            if let url = URL(string: item.thumbnail), !item.thumbnail.isEmpty { AsyncImage(url: url) { $0.resizable().scaledToFill() } placeholder: { Color.clear } }
        }.frame(width: 60, height: 60).clipShape(RoundedRectangle(cornerRadius: 14, style: .continuous))
    }
}

struct ItemRow: View {
    @EnvironmentObject var model: AppModel
    let item: Item
    @State private var preview: URL?

    var body: some View {
        Card {
            VStack(spacing: 12) {
                HStack(spacing: 12) {
                    Thumb(item: item)
                    VStack(alignment: .leading, spacing: 4) {
                        Text(item.title).font(.subheadline.weight(.semibold)).lineLimit(2)
                        Text("\(item.site) · \(item.detail)").font(.caption).foregroundStyle(item.state == .failed ? Color.warn : .soft).lineLimit(4).monospacedDigit()
                    }.frame(maxWidth: .infinity, alignment: .leading)
                    action
                }
                if item.state.isBusy && item.state != .waiting { Bar(percent: item.percent) }
            }
        }
        .contentShape(Rectangle())
        .onTapGesture { if item.state == .saved { preview = item.fileURLs.first } else if !item.state.isBusy { model.retry(item) } }
        .quickLookPreview($preview, in: item.fileURLs)
        .contextMenu {
            if !item.fileURLs.isEmpty { ShareLink(items: item.fileURLs) }
            Button { UIPasteboard.general.string = item.url } label: { Label("Copy link", systemImage: "link") }
            if !item.state.isBusy {
                Button { model.retry(item) } label: { Label("Download again", systemImage: "arrow.clockwise") }
                Button(role: .destructive) { model.remove(item, deletingFiles: true) } label: { Label(item.files.isEmpty ? "Remove" : "Delete file", systemImage: "trash") }
            }
        }
    }

    @ViewBuilder private var action: some View {
        if item.state.isBusy { round("xmark", "Stop") { model.stop(item) } }
        else if item.state == .saved && !item.fileURLs.isEmpty {
            ShareLink(items: item.fileURLs) { Image(systemName: "square.and.arrow.up").font(.subheadline.weight(.semibold)).frame(width: 38, height: 38).background(Color.white.opacity(0.07), in: Circle()) }.accessibilityLabel("Share")
        } else { round("arrow.clockwise", "Try again") { model.retry(item) } }
    }

    private func round(_ icon: String, _ label: String, _ tap: @escaping () -> Void) -> some View {
        Button(action: tap) { Image(systemName: icon).font(.subheadline.weight(.semibold)).foregroundStyle(.white).frame(width: 38, height: 38).background(Color.white.opacity(0.07), in: Circle()) }.accessibilityLabel(label)
    }
}

struct Bar: View {
    let percent: Double
    @State private var moving = false
    var body: some View {
        GeometryReader { g in
            ZStack(alignment: .leading) {
                Capsule().fill(Color.white.opacity(0.08))
                if percent >= 0 { Capsule().fill(brand).frame(width: max(6, g.size.width * min(1, percent / 100))).animation(.linear(duration: 0.25), value: percent) }
                else {
                    Capsule().fill(brand).frame(width: g.size.width * 0.3).offset(x: moving ? g.size.width * 0.7 : 0)
                        .onAppear { withAnimation(.easeInOut(duration: 0.9).repeatForever(autoreverses: true)) { moving = true } }
                }
            }
        }.frame(height: 5).accessibilityValue(percent >= 0 ? "\(Int(percent)) percent" : "Working")
    }
}

struct LibraryView: View {
    @EnvironmentObject var model: AppModel
    private var saved: [Item] { model.items.filter { $0.state == .saved && !$0.fileURLs.isEmpty } }
    var body: some View {
        ZStack {
            Backdrop()
            ScrollView {
                VStack(alignment: .leading, spacing: 14) {
                    Text("Library").font(.system(size: 30, weight: .bold, design: .rounded)).padding(.top, 22)
                    Text("Everything is also in the Files app, under On My iPhone → Siphon.").font(.footnote).foregroundStyle(Color.soft)
                    if saved.isEmpty { Text("Nothing saved yet.").foregroundStyle(Color.soft).frame(maxWidth: .infinity, minHeight: 160) }
                    ForEach(saved) { ItemRow(item: $0) }
                }.padding(.horizontal, 18).padding(.bottom, 24).frame(maxWidth: 640).frame(maxWidth: .infinity)
            }
        }
    }
}

struct SettingsView: View {
    @EnvironmentObject var model: AppModel
    @State private var site: SignInSite?
    @State private var answer = ""
    @State private var copied = false

    var body: some View {
        ZStack {
            Backdrop()
            ScrollView {
                VStack(alignment: .leading, spacing: 16) {
                    Text("Settings").font(.system(size: 30, weight: .bold, design: .rounded)).padding(.top, 22)
                    Card {
                        VStack(alignment: .leading, spacing: 12) {
                            Toggle("Save videos and pictures to Photos", isOn: $model.photos)
                            hint("They are always in the Files app too. Audio only goes to Files, because Photos can't hold it.")
                            Divider()
                            Text("Video quality").font(.subheadline.weight(.semibold))
                            hint("Siphon saves H.264 or H.265, because Photos can't play VP9. On YouTube that means up to 1080p. Nothing is converted, so it's quick.")
                        }
                    }
                    Card {
                        VStack(alignment: .leading, spacing: 12) {
                            Text("Signed-in downloads").font(.subheadline.weight(.semibold))
                            hint("For posts that need a login. The login stays on this phone and is only used to talk to that site.")
                            LazyVGrid(columns: [GridItem(.adaptive(minimum: 128), spacing: 8)], spacing: 8) {
                                ForEach(SignIn.sites) { s in
                                    Button { site = s } label: {
                                        HStack(spacing: 6) { if model.signedIn.contains(s.name) { Image(systemName: "checkmark.circle.fill").foregroundStyle(Color.aqua) }; Text(s.name) }.frame(maxWidth: .infinity).modifier(Chip())
                                    }
                                }
                            }
                            if !model.signedIn.isEmpty { Button("Sign out of everything", role: .destructive) { Task { await SignIn.signOut(); model.signedIn = [] } }.font(.footnote) }
                        }
                    }.tint(.white)
                    Card {
                        VStack(alignment: .leading, spacing: 12) {
                            Toggle("Tell me about new versions", isOn: $model.checkUpdates)
                            row("Check for a new Siphon") { Task { answer = "Checking…"; answer = await model.checkForUpdate(asked: true) } }
                            if !answer.isEmpty { hint(answer) }
                            row(model.updatingEngine ? "Updating…" : "Update download engine") { Task { await model.updateEngine() } }.disabled(model.updatingEngine)
                            hint(model.engine)
                            row(copied ? "Copied" : "Copy activity log") { UIPasteboard.general.string = Log.text; copied = true }
                        }
                    }
                    VStack(alignment: .leading, spacing: 6) {
                        hint("Siphon \(AppModel.version). Keep Siphon open while it downloads: iOS pauses apps that leave the screen.")
                        hint("Only download what you have the right to save. Built on yt-dlp and Python.")
                        Link("Source code on GitHub", destination: URL(string: "https://github.com/otterdrew/siphon")!).font(.footnote)
                    }
                }.padding(.horizontal, 18).padding(.bottom, 24).frame(maxWidth: 640).frame(maxWidth: .infinity)
            }
        }.sheet(item: $site) { s in SignInSheet(site: s) { model.signedIn = SignIn.signedIn() } }
    }

    private func hint(_ s: String) -> some View { Text(s).font(.footnote).foregroundStyle(Color.soft).fixedSize(horizontal: false, vertical: true) }
    private func row(_ s: String, _ tap: @escaping () -> Void) -> some View { Button(action: tap) { Text(s).font(.subheadline.weight(.medium)).foregroundStyle(Color.aqua).frame(minHeight: 32) } }
}
