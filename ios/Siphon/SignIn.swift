import SwiftUI
import WebKit

struct SignInSite: Identifiable { let name, login: String; let domains, session: [String]; var id: String { name } }

/// Sign-in pages inside the app. The resulting cookies are kept in a private file that only yt-dlp reads.
@MainActor
enum SignIn {
    static let sites = [
        SignInSite(name: "Instagram", login: "https://www.instagram.com/accounts/login/", domains: ["instagram.com"], session: ["sessionid"]),
        SignInSite(name: "X", login: "https://x.com/i/flow/login", domains: ["x.com", "twitter.com"], session: ["auth_token"]),
        SignInSite(name: "Facebook", login: "https://m.facebook.com/login/", domains: ["facebook.com"], session: ["c_user"]),
        SignInSite(name: "TikTok", login: "https://www.tiktok.com/login", domains: ["tiktok.com"], session: ["sessionid", "sid_tt"]),
        SignInSite(name: "Reddit", login: "https://www.reddit.com/login/", domains: ["reddit.com"], session: ["reddit_session", "token_v2"]),
        SignInSite(name: "Threads", login: "https://www.threads.net/login", domains: ["threads.net", "threads.com"], session: ["sessionid"]),
        SignInSite(name: "Pinterest", login: "https://www.pinterest.com/login/", domains: ["pinterest.com"], session: ["_pinterest_sess"]),
        SignInSite(name: "Twitch", login: "https://www.twitch.tv/login", domains: ["twitch.tv"], session: ["auth-token"]),
        SignInSite(name: "Vimeo", login: "https://vimeo.com/log_in", domains: ["vimeo.com"], session: ["vimeo"]),
        SignInSite(name: "Bilibili", login: "https://passport.bilibili.com/login", domains: ["bilibili.com"], session: ["SESSDATA"]),
    ]

    private static func on(_ domain: String, _ site: SignInSite) -> Bool {
        let d = domain.hasPrefix(".") ? String(domain.dropFirst()) : domain
        return site.domains.contains { d == $0 || d.hasSuffix("." + $0) }
    }

    static func signedIn() -> [String] {
        guard let text = try? String(contentsOf: Engine.cookies, encoding: .utf8) else { return [] }
        let rows = text.split(separator: "\n").map { $0.replacingOccurrences(of: "#HttpOnly_", with: "").components(separatedBy: "\t") }.filter { $0.count >= 7 }
        return sites.filter { s in rows.contains { on($0[0], s) && s.session.contains($0[5]) && !$0[6].isEmpty } }.map(\.name)
    }

    /// Writes the cookies of the sites above in the text format yt-dlp reads.
    static func store() async {
        let all = await WKWebsiteDataStore.default().httpCookieStore.allCookies().filter { c in sites.contains { on(c.domain, $0) } }
        let lines = all.map { c in
            [(c.isHTTPOnly ? "#HttpOnly_" : "") + c.domain, c.domain.hasPrefix(".") ? "TRUE" : "FALSE", c.path, c.isSecure ? "TRUE" : "FALSE",
             String(Int(c.expiresDate?.timeIntervalSince1970 ?? 0)), c.name, c.value].joined(separator: "\t")
        }
        let text = "# Netscape HTTP Cookie File\n\n" + lines.joined(separator: "\n") + "\n"
        try? text.write(to: Engine.cookies, atomically: true, encoding: .utf8)
        try? FileManager.default.setAttributes([.protectionKey: FileProtectionType.completeUntilFirstUserAuthentication], ofItemAtPath: Engine.cookies.path)
        var file = Engine.cookies, keep = URLResourceValues()
        keep.isExcludedFromBackup = true
        try? file.setResourceValues(keep)
    }

    static func signOut() async {
        try? FileManager.default.removeItem(at: Engine.cookies)
        await WKWebsiteDataStore.default().removeData(ofTypes: WKWebsiteDataStore.allWebsiteDataTypes(), modifiedSince: .distantPast)
    }
}

struct SignInSheet: View {
    let site: SignInSite
    let done: () -> Void
    @Environment(\.dismiss) private var dismiss
    var body: some View {
        NavigationStack {
            LoginPage(url: URL(string: site.login)!).ignoresSafeArea(edges: .bottom)
                .navigationTitle("Sign in to \(site.name)").navigationBarTitleDisplayMode(.inline)
                .toolbar {
                    ToolbarItem(placement: .cancellationAction) { Button("Cancel") { dismiss() } }
                    ToolbarItem(placement: .confirmationAction) { Button("Done") { Task { await SignIn.store(); done(); dismiss() } } }
                }
        }.preferredColorScheme(.dark)
    }
}

private struct LoginPage: UIViewRepresentable {
    let url: URL
    func makeUIView(context: Context) -> WKWebView {
        let config = WKWebViewConfiguration()
        config.applicationNameForUserAgent = "Version/18.0 Mobile/15E148 Safari/604.1"
        let view = WKWebView(frame: .zero, configuration: config)
        view.load(URLRequest(url: url))
        return view
    }
    func updateUIView(_ view: WKWebView, context: Context) {}
}
