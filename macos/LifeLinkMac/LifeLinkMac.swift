import AppKit
import WebKit

@MainActor
final class LifeLinkAppDelegate: NSObject, NSApplicationDelegate, WKNavigationDelegate, WKUIDelegate, WKDownloadDelegate, WKScriptMessageHandler {
    private let startURL = URL(string: "https://rhaque300.github.io/LifeLink/")!
    private let externalSchemes: Set<String> = [
        "mailto", "tel", "sms", "facetime", "maps",
        "zoomus", "msteams", "slack", "discord"
    ]

    private var window: NSWindow?
    private var webView: WKWebView?
    private var addressField: NSTextField?
    private var backButton: NSButton?
    private var forwardButton: NSButton?
    private var progressIndicator: NSProgressIndicator?

    private var progressObservation: NSKeyValueObservation?
    private var backObservation: NSKeyValueObservation?
    private var forwardObservation: NSKeyValueObservation?

    func applicationDidFinishLaunching(_ notification: Notification) {
        installMainMenu()

        let configuration = WKWebViewConfiguration()
        let nativeRuntimeScript = WKUserScript(
            source: "window.__LIFELINK_NATIVE_MAC__ = true; window.__LIFELINK_NATIVE_MAC_VPN__ = true;",
            injectionTime: .atDocumentStart,
            forMainFrameOnly: true
        )
        configuration.userContentController.addUserScript(nativeRuntimeScript)
        configuration.userContentController.add(self, name: "lifelinkNative")
        // Keep website sessions in WebKit's persistent, app-scoped data store.
        // It is separate from Safari and other browsers' profiles.
        configuration.websiteDataStore = .default()

        let view = WKWebView(frame: .zero, configuration: configuration)
        view.navigationDelegate = self
        view.uiDelegate = self
        view.allowsBackForwardNavigationGestures = true
        webView = view

        let root = NSView()
        root.translatesAutoresizingMaskIntoConstraints = false

        let navigation = NSStackView()
        navigation.orientation = .horizontal
        navigation.alignment = .centerY
        navigation.distribution = .fill
        navigation.spacing = 8
        navigation.translatesAutoresizingMaskIntoConstraints = false

        let back = makeNavigationButton(
            symbol: "chevron.left",
            label: "Back",
            action: #selector(goBack)
        )
        let forward = makeNavigationButton(
            symbol: "chevron.right",
            label: "Forward",
            action: #selector(goForward)
        )
        let reload = makeNavigationButton(
            symbol: "arrow.clockwise",
            label: "Reload",
            action: #selector(reloadPage)
        )
        let home = makeNavigationButton(
            symbol: "house",
            label: "Home",
            action: #selector(goHome)
        )
        backButton = back
        forwardButton = forward

        let address = NSTextField()
        address.placeholderString = "Search or enter a website address"
        address.stringValue = startURL.absoluteString
        address.bezelStyle = .roundedBezel
        address.controlSize = .large
        address.target = self
        address.action = #selector(openAddress(_:))
        address.setAccessibilityLabel("Website address or search")
        address.setAccessibilityIdentifier("lifelink-address")
        addressField = address

        navigation.addArrangedSubview(back)
        navigation.addArrangedSubview(forward)
        navigation.addArrangedSubview(reload)
        navigation.addArrangedSubview(home)
        navigation.addArrangedSubview(address)

        let progress = NSProgressIndicator()
        progress.style = .bar
        progress.minValue = 0
        progress.maxValue = 1
        progress.doubleValue = 0
        progress.isIndeterminate = false
        progress.isHidden = true
        progress.setAccessibilityLabel("Page load progress")
        progress.translatesAutoresizingMaskIntoConstraints = false
        progressIndicator = progress

        view.translatesAutoresizingMaskIntoConstraints = false
        root.addSubview(navigation)
        root.addSubview(progress)
        root.addSubview(view)

        NSLayoutConstraint.activate([
            navigation.topAnchor.constraint(equalTo: root.topAnchor, constant: 7),
            navigation.leadingAnchor.constraint(equalTo: root.leadingAnchor, constant: 12),
            navigation.trailingAnchor.constraint(equalTo: root.trailingAnchor, constant: -12),
            navigation.heightAnchor.constraint(equalToConstant: 36),
            address.widthAnchor.constraint(greaterThanOrEqualToConstant: 220),

            progress.topAnchor.constraint(equalTo: navigation.bottomAnchor, constant: 7),
            progress.leadingAnchor.constraint(equalTo: root.leadingAnchor),
            progress.trailingAnchor.constraint(equalTo: root.trailingAnchor),
            progress.heightAnchor.constraint(equalToConstant: 2),

            view.topAnchor.constraint(equalTo: progress.bottomAnchor),
            view.leadingAnchor.constraint(equalTo: root.leadingAnchor),
            view.trailingAnchor.constraint(equalTo: root.trailingAnchor),
            view.bottomAnchor.constraint(equalTo: root.bottomAnchor)
        ])

        let appWindow = NSWindow(
            contentRect: NSRect(x: 0, y: 0, width: 1280, height: 820),
            styleMask: [.titled, .closable, .miniaturizable, .resizable],
            backing: .buffered,
            defer: false
        )
        appWindow.title = "LifeLink"
        appWindow.minSize = NSSize(width: 760, height: 560)
        appWindow.setFrameAutosaveName("LifeLink.MainWindow")
        appWindow.center()
        appWindow.contentView = root
        appWindow.isReleasedWhenClosed = false
        appWindow.makeKeyAndOrderFront(nil)
        window = appWindow

        observeNavigationState(of: view)
        view.load(URLRequest(url: startURL, cachePolicy: .useProtocolCachePolicy, timeoutInterval: 30))
        NSApp.activate(ignoringOtherApps: true)
    }

    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool {
        true
    }


    func userContentController(_ userContentController: WKUserContentController, didReceive message: WKScriptMessage) {
        guard message.name == "lifelinkNative",
              message.frameInfo.isMainFrame,
              message.frameInfo.securityOrigin.protocol == "https",
              message.frameInfo.securityOrigin.host == "rhaque300.github.io",
              let body = message.body as? [String: Any],
              let type = body["type"] as? String else { return }

        switch type {
        case "lifelink.vpn.getStatus":
            if tunnelblickApplicationURL() == nil {
                publishVpnStatus(
                    "missing-runtime",
                    "Free Tunnelblick is required on macOS. Install it, then return here to import a free relay profile."
                )
            } else {
                publishVpnStatus(
                    "disconnected",
                    "Tunnelblick is installed. LifeLink can hand it a selected free profile; confirm and manage the tunnel in Tunnelblick."
                )
            }
        case "lifelink.vpn.connect":
            guard let ip = body["ip"] as? String,
                  let configBase64 = body["configBase64"] as? String else {
                publishVpnStatus("error", "The selected free VPN relay did not include a valid OpenVPN profile.")
                return
            }
            guard let tunnelblickURL = tunnelblickApplicationURL() else {
                publishVpnStatus(
                    "missing-runtime",
                    "Tunnelblick is not installed. Install the free macOS client, then select Connect again."
                )
                NSWorkspace.shared.open(URL(string: "https://www.tunnelblick.net/downloads.html")!)
                return
            }
            do {
                let profileURL = try writeTunnelblickProfile(ip: ip, configBase64: configBase64)
                NSWorkspace.shared.open(
                    [profileURL],
                    withApplicationAt: tunnelblickURL,
                    configuration: NSWorkspace.OpenConfiguration()
                ) { [weak self] _, error in
                    DispatchQueue.main.async {
                        if let error {
                            self?.publishVpnStatus("error", "Could not open the profile in Tunnelblick: " + error.localizedDescription)
                        } else {
                            self?.publishVpnStatus(
                                "handoff",
                                "Profile opened in Tunnelblick. Confirm the import and connect there. LifeLink cannot verify Tunnelblick's tunnel state or disconnect it."
                            )
                        }
                    }
                }
            } catch {
                publishVpnStatus("error", error.localizedDescription)
            }
        case "lifelink.vpn.disconnect":
            publishVpnStatus(
                "disconnected",
                "Tunnelblick controls this macOS connection. Use Tunnelblick's menu to disconnect; LifeLink does not claim to control or verify its tunnel."
            )
        default:
            break
        }
    }

    private func tunnelblickApplicationURL() -> URL? {
        NSWorkspace.shared.urlForApplication(withBundleIdentifier: "net.tunnelblick.tunnelblick")
    }

    private func publishVpnStatus(_ status: String, _ message: String) {
        let payload: [String: String] = ["status": status, "message": message]
        guard
            let data = try? JSONSerialization.data(withJSONObject: payload),
            let json = String(data: data, encoding: .utf8)
        else { return }
        webView?.evaluateJavaScript(
            "window.dispatchEvent(new CustomEvent('lifelink.vpnStatus', { detail: \(json) }));",
            completionHandler: nil
        )
    }

    private func writeTunnelblickProfile(ip: String, configBase64: String) throws -> URL {
        let octets = ip.split(separator: ".").compactMap { Int($0) }
        guard octets.count == 4, octets.allSatisfy({ (0...255).contains($0) }) else {
            throw NSError(domain: "LifeLinkVPN", code: 1, userInfo: [NSLocalizedDescriptionKey: "The selected VPN relay address is invalid."])
        }
        guard let data = Data(base64Encoded: configBase64), data.count <= 512 * 1024,
              let profile = String(data: data, encoding: .utf8) else {
            throw NSError(domain: "LifeLinkVPN", code: 2, userInfo: [NSLocalizedDescriptionKey: "The free relay returned an invalid or oversized OpenVPN profile."])
        }

        let blocked: Set<String> = [
            "plugin", "script-security", "up", "down", "route-up", "route-pre-down",
            "ipchange", "tls-verify", "client-connect", "client-disconnect",
            "learn-address", "management", "config", "cd", "daemon", "service",
            "log", "log-append", "writepid", "status", "pkcs11-provider",
            "askpass", "auth-user-pass-verify"
        ]
        let inlineBlocks: Set<String> = [
            "ca", "cert", "key", "tls-auth", "tls-crypt", "tls-crypt-v2",
            "dh", "extra-certs", "pkcs12", "secret", "crl-verify", "auth-user-pass"
        ]
        let fileDirectives: Set<String> = [
            "ca", "cert", "key", "tls-auth", "tls-crypt", "tls-crypt-v2",
            "dh", "extra-certs", "pkcs12", "secret", "crl-verify"
        ]
        var output: [String] = []
        var activeInlineBlock: String?
        var discardInlineBlock = false
        var foundRemote = false
        var legacyCipher: String?
        var compressionCompatibilityRequired = false
        var allowCompressionSpecified = false

        for raw in profile.replacingOccurrences(of: "\\r\\n", with: "\\n")
            .replacingOccurrences(of: "\\r", with: "\\n").components(separatedBy: "\\n") {
            let line = raw.trimmingCharacters(in: .whitespacesAndNewlines)

            if let activeBlock = activeInlineBlock {
                if !discardInlineBlock { output.append(raw) }
                if line.hasPrefix("</") {
                    let closingName = line.hasSuffix(">")
                        ? String(line.dropFirst(2).dropLast()).trimmingCharacters(in: .whitespacesAndNewlines)
                        : ""
                    guard closingName.caseInsensitiveCompare(activeBlock) == .orderedSame else {
                        throw NSError(domain: "LifeLinkVPN", code: 6, userInfo: [NSLocalizedDescriptionKey: "The OpenVPN profile contains a mismatched inline credential block."])
                    }
                    activeInlineBlock = nil
                    discardInlineBlock = false
                } else if line.hasPrefix("<") {
                    throw NSError(domain: "LifeLinkVPN", code: 7, userInfo: [NSLocalizedDescriptionKey: "The OpenVPN profile contains a nested inline credential block."])
                }
                continue
            }

            if line.isEmpty || line.hasPrefix("#") || line.hasPrefix(";") {
                output.append(raw)
                continue
            }
            if line.hasPrefix("</") {
                throw NSError(domain: "LifeLinkVPN", code: 8, userInfo: [NSLocalizedDescriptionKey: "The OpenVPN profile contains an unexpected inline-block closing tag."])
            }
            if line.hasPrefix("<") {
                guard line.hasSuffix(">") else {
                    throw NSError(domain: "LifeLinkVPN", code: 9, userInfo: [NSLocalizedDescriptionKey: "The OpenVPN profile contains an invalid inline credential block."])
                }
                let blockName = String(line.dropFirst().dropLast())
                    .trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
                guard inlineBlocks.contains(blockName) else {
                    throw NSError(domain: "LifeLinkVPN", code: 10, userInfo: [NSLocalizedDescriptionKey: "The OpenVPN profile contains an unsupported inline block: " + blockName])
                }
                activeInlineBlock = blockName
                discardInlineBlock = blockName == "auth-user-pass"
                if !discardInlineBlock { output.append(raw) }
                continue
            }

            let fields = line.split(whereSeparator: { $0.isWhitespace })
            guard let directive = fields.first?.lowercased() else { continue }
            if directive == "cipher" {
                guard fields.count > 1 else {
                    throw NSError(domain: "LifeLinkVPN", code: 13, userInfo: [NSLocalizedDescriptionKey: "The OpenVPN profile contains a cipher directive without an algorithm."])
                }
                legacyCipher = String(fields[1]).trimmingCharacters(in: CharacterSet(charactersIn: "\"'")).uppercased()
            }
            if directive == "comp-lzo" || directive == "compress" {
                compressionCompatibilityRequired = true
            }
            if directive == "allow-compression" {
                allowCompressionSpecified = true
            }
            if blocked.contains(directive) {
                throw NSError(domain: "LifeLinkVPN", code: 3, userInfo: [NSLocalizedDescriptionKey: "The OpenVPN profile contains a blocked command: " + directive])
            }
            if directive == "remote" {
                guard fields.count >= 2, String(fields[1]) == ip else {
                    throw NSError(domain: "LifeLinkVPN", code: 4, userInfo: [NSLocalizedDescriptionKey: "The OpenVPN profile server does not match the selected free relay."])
                }
                foundRemote = true
            }
            if directive == "auth-user-pass" || directive == "block-outside-dns" {
                continue
            }
            if fileDirectives.contains(directive) {
                throw NSError(domain: "LifeLinkVPN", code: 11, userInfo: [NSLocalizedDescriptionKey: "The OpenVPN profile references an external credential file that is not included in the selected relay profile: " + directive])
            }
            output.append(raw)
        }

        guard activeInlineBlock == nil else {
            throw NSError(domain: "LifeLinkVPN", code: 12, userInfo: [NSLocalizedDescriptionKey: "The OpenVPN profile contains an unterminated inline credential block: " + (activeInlineBlock ?? "unknown")])
        }

        guard foundRemote else {
            throw NSError(domain: "LifeLinkVPN", code: 5, userInfo: [NSLocalizedDescriptionKey: "The OpenVPN profile did not identify the selected free relay."])
        }

        if let legacyCipher {
            let compatibleLegacyCiphers: Set<String> = ["AES-128-CBC", "AES-256-CBC"]
            let defaultCiphers: Set<String> = ["AES-128-GCM", "AES-256-GCM", "CHACHA20-POLY1305"]
            if compatibleLegacyCiphers.contains(legacyCipher) {
                if let index = output.lastIndex(where: {
                    $0.trimmingCharacters(in: .whitespaces).lowercased().hasPrefix("data-ciphers ")
                }) {
                    let fields = output[index].split(whereSeparator: { $0.isWhitespace })
                    let configured = fields.count > 1
                        ? String(fields[1]).trimmingCharacters(in: CharacterSet(charactersIn: "\"'"))
                        : "DEFAULT"
                    var ciphers = configured.split(separator: ":").map(String.init)
                    if !ciphers.contains(where: { $0.caseInsensitiveCompare(legacyCipher) == .orderedSame }) {
                        ciphers.append(legacyCipher)
                    }
                    output[index] = "data-ciphers " + ciphers.joined(separator: ":")
                } else {
                    // OpenVPN 2.7 no longer adds legacy cipher values to TLS negotiation automatically.
                    output.append("data-ciphers AES-256-GCM:AES-128-GCM:\(legacyCipher)")
                }
            } else if !defaultCiphers.contains(legacyCipher) {
                throw NSError(domain: "LifeLinkVPN", code: 14, userInfo: [NSLocalizedDescriptionKey: "The free relay requests an unsupported or insecure data-channel cipher: " + legacyCipher])
            }
        }

        let fileManager = FileManager.default
        let support = try fileManager.url(
            for: .applicationSupportDirectory,
            in: .userDomainMask,
            appropriateFor: nil,
            create: true
        )
        let folder = support.appendingPathComponent("LifeLink/Vpn/Tunnelblick", isDirectory: true)
        try fileManager.createDirectory(
            at: folder,
            withIntermediateDirectories: true,
            attributes: [.posixPermissions: 0o700]
        )
        let profileURL = folder.appendingPathComponent("LifeLink-\(ip).ovpn")
        let authURL = folder.appendingPathComponent("auth-\(ip).txt")
        try Data("vpn\nvpn\n".utf8).write(to: authURL, options: .atomic)
        try fileManager.setAttributes([.posixPermissions: 0o600], ofItemAtPath: authURL.path)

        if !output.contains(where: { $0.trimmingCharacters(in: .whitespaces).lowercased().hasPrefix("redirect-gateway") }) {
            output.append("redirect-gateway def1")
        }
        if !output.contains(where: { $0.trimmingCharacters(in: .whitespaces).lowercased() == "block-ipv6" }) {
            output.append("block-ipv6")
        }
        if compressionCompatibilityRequired && !allowCompressionSpecified {
            // Accept compressed packets from legacy public relays, but never compress client traffic.
            output.append("allow-compression asym")
        }
        let escapedAuthPath = authURL.path.replacingOccurrences(of: "\\", with: "\\\\").replacingOccurrences(of: "\"", with: "\\\"")
        output.append("auth-user-pass \"\(escapedAuthPath)\"")
        try (output.joined(separator: "\n") + "\n").write(
            to: profileURL,
            atomically: true,
            encoding: .utf8
        )
        try fileManager.setAttributes([.posixPermissions: 0o600], ofItemAtPath: profileURL.path)
        return profileURL
    }

    private func makeNavigationButton(symbol: String, label: String, action: Selector) -> NSButton {
        let image = NSImage(
            systemSymbolName: symbol,
            accessibilityDescription: label
        ) ?? NSImage(size: NSSize(width: 16, height: 16))
        let button = NSButton(image: image, target: self, action: action)
        button.bezelStyle = .texturedRounded
        button.controlSize = .large
        button.imagePosition = .imageOnly
        button.toolTip = label
        button.setAccessibilityLabel(label)
        return button
    }

    private func installMainMenu() {
        let mainMenu = NSMenu()

        let appItem = NSMenuItem()
        let appMenu = NSMenu(title: "LifeLink")
        let about = NSMenuItem(
            title: "About LifeLink",
            action: #selector(NSApplication.orderFrontStandardAboutPanel(_:)),
            keyEquivalent: ""
        )
        about.target = NSApp
        appMenu.addItem(about)
        appMenu.addItem(.separator())
        let quit = NSMenuItem(
            title: "Quit LifeLink",
            action: #selector(NSApplication.terminate(_:)),
            keyEquivalent: "q"
        )
        quit.target = NSApp
        appMenu.addItem(quit)
        appItem.submenu = appMenu
        mainMenu.addItem(appItem)

        let viewItem = NSMenuItem()
        let viewMenu = NSMenu(title: "View")
        viewMenu.addItem(menuItem("Back", action: #selector(goBack), key: "["))
        viewMenu.addItem(menuItem("Forward", action: #selector(goForward), key: "]"))
        viewMenu.addItem(.separator())
        viewMenu.addItem(menuItem("Reload", action: #selector(reloadPage), key: "r"))
        viewMenu.addItem(menuItem("Home", action: #selector(goHome), key: "0"))
        viewMenu.addItem(.separator())
        viewMenu.addItem(menuItem("Focus Address Bar", action: #selector(focusAddressBar), key: "l"))
        viewItem.submenu = viewMenu
        mainMenu.addItem(viewItem)

        NSApp.mainMenu = mainMenu
    }

    private func menuItem(_ title: String, action: Selector, key: String) -> NSMenuItem {
        let item = NSMenuItem(title: title, action: action, keyEquivalent: key)
        item.target = self
        item.keyEquivalentModifierMask = [.command]
        return item
    }

    private func observeNavigationState(of view: WKWebView) {
        progressObservation = view.observe(\.estimatedProgress, options: [.initial, .new]) { [weak self] page, _ in
            DispatchQueue.main.async {
                guard let self else { return }
                let value = page.estimatedProgress
                self.progressIndicator?.doubleValue = value
                self.progressIndicator?.isHidden = value >= 1
            }
        }
        backObservation = view.observe(\.canGoBack, options: [.initial, .new]) { [weak self] _, _ in
            DispatchQueue.main.async { self?.synchroniseNavigationControls() }
        }
        forwardObservation = view.observe(\.canGoForward, options: [.initial, .new]) { [weak self] _, _ in
            DispatchQueue.main.async { self?.synchroniseNavigationControls() }
        }
    }

    private func synchroniseNavigationControls() {
        backButton?.isEnabled = webView?.canGoBack ?? false
        forwardButton?.isEnabled = webView?.canGoForward ?? false
    }

    private func isSafeWebURL(_ url: URL) -> Bool {
        guard
            let scheme = url.scheme?.lowercased(),
            scheme == "https" || scheme == "http",
            let host = url.host,
            !host.isEmpty,
            url.user == nil,
            url.password == nil
        else {
            return false
        }
        return true
    }

    private func resolveAddress(_ value: String) -> URL? {
        let input = value.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !input.isEmpty else { return nil }

        if input.contains(where: { $0.isWhitespace }) ||
            (!input.contains(".") && input != "localhost") {
            var components = URLComponents(string: "https://www.google.com/search")
            components?.queryItems = [URLQueryItem(name: "q", value: input)]
            return components?.url
        }

        if let direct = URL(string: input), isSafeWebURL(direct) {
            return direct
        }
        if let https = URL(string: "https://" + input), isSafeWebURL(https) {
            return https
        }
        return nil
    }

    private func updateAddressAndTitle() {
        if let url = webView?.url, isSafeWebURL(url) {
            addressField?.stringValue = url.absoluteString
        }
        let title = webView?.title?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
        window?.title = title.isEmpty ? "LifeLink" : "\(title) — LifeLink"
        synchroniseNavigationControls()
    }

    private func openExternalURL(_ url: URL) {
        guard let scheme = url.scheme?.lowercased(), externalSchemes.contains(scheme) else {
            return
        }
        NSWorkspace.shared.open(url)
    }

    @objc private func goBack() {
        guard webView?.canGoBack == true else { return }
        webView?.goBack()
    }

    @objc private func goForward() {
        guard webView?.canGoForward == true else { return }
        webView?.goForward()
    }

    @objc private func reloadPage() {
        guard let webView else { return }
        if webView.isLoading {
            webView.stopLoading()
        } else {
            webView.reload()
        }
    }

    @objc private func goHome() {
        webView?.load(URLRequest(url: startURL))
    }

    @objc private func focusAddressBar() {
        guard let addressField else { return }
        window?.makeFirstResponder(addressField)
        addressField.selectText(nil)
    }

    @objc private func openAddress(_ sender: Any?) {
        guard let raw = addressField?.stringValue, let url = resolveAddress(raw) else {
            let alert = NSAlert()
            alert.messageText = "Enter a valid website address"
            alert.informativeText = "Use an HTTP or HTTPS website address, or enter words to search."
            alert.alertStyle = .informational
            alert.runModal()
            return
        }
        addressField?.stringValue = url.absoluteString
        webView?.load(URLRequest(url: url))
    }

    func webView(
        _ webView: WKWebView,
        createWebViewWith configuration: WKWebViewConfiguration,
        for navigationAction: WKNavigationAction,
        windowFeatures: WKWindowFeatures
    ) -> WKWebView? {
        guard let url = navigationAction.request.url else { return nil }
        if isSafeWebURL(url) {
            webView.load(navigationAction.request)
        } else {
            openExternalURL(url)
        }
        return nil
    }

    func webView(
        _ webView: WKWebView,
        decidePolicyFor navigationAction: WKNavigationAction,
        decisionHandler: @escaping (WKNavigationActionPolicy) -> Void
    ) {
        guard let url = navigationAction.request.url else {
            decisionHandler(.cancel)
            return
        }

        if isSafeWebURL(url) {
            decisionHandler(.allow)
            return
        }

        openExternalURL(url)
        decisionHandler(.cancel)
    }

    func webView(
        _ webView: WKWebView,
        didStartProvisionalNavigation navigation: WKNavigation!
    ) {
        progressIndicator?.doubleValue = 0
        progressIndicator?.isHidden = false
        synchroniseNavigationControls()
    }

    func webView(
        _ webView: WKWebView,
        didCommit navigation: WKNavigation!
    ) {
        updateAddressAndTitle()
    }

    func webView(
        _ webView: WKWebView,
        didFinish navigation: WKNavigation!
    ) {
        progressIndicator?.doubleValue = 1
        progressIndicator?.isHidden = true
        updateAddressAndTitle()
    }

    func webView(
        _ webView: WKWebView,
        didFail navigation: WKNavigation!,
        withError error: Error
    ) {
        progressIndicator?.isHidden = true
        synchroniseNavigationControls()
    }

    func webView(
        _ webView: WKWebView,
        didFailProvisionalNavigation navigation: WKNavigation!,
        withError error: Error
    ) {
        progressIndicator?.isHidden = true
        synchroniseNavigationControls()
    }

    func webView(
        _ webView: WKWebView,
        runOpenPanelWith parameters: WKOpenPanelParameters,
        initiatedByFrame frame: WKFrameInfo,
        completionHandler: @escaping ([URL]?) -> Void
    ) {
        let panel = NSOpenPanel()
        panel.title = "Choose files for LifeLink"
        panel.canChooseFiles = true
        panel.canChooseDirectories = false
        panel.allowsMultipleSelection = parameters.allowsMultipleSelection
        panel.begin { response in
            completionHandler(response == .OK ? panel.urls : nil)
        }
    }

    func webView(
        _ webView: WKWebView,
        navigationAction: WKNavigationAction,
        didBecome download: WKDownload
    ) {
        download.delegate = self
    }

    func webView(
        _ webView: WKWebView,
        navigationResponse: WKNavigationResponse,
        didBecome download: WKDownload
    ) {
        download.delegate = self
    }

    func download(
        _ download: WKDownload,
        decideDestinationUsing response: URLResponse,
        suggestedFilename: String,
        completionHandler: @escaping (URL?) -> Void
    ) {
        let panel = NSSavePanel()
        panel.title = "Save download"
        panel.nameFieldStringValue = suggestedFilename
        panel.canCreateDirectories = true
        panel.begin { result in
            completionHandler(result == .OK ? panel.url : nil)
        }
    }

    func download(_ download: WKDownload, didFailWithError error: Error, resumeData: Data?) {
        let alert = NSAlert()
        alert.messageText = "Download failed"
        alert.informativeText = error.localizedDescription
        alert.alertStyle = .warning
        alert.runModal()
    }

    func downloadDidFinish(_ download: WKDownload) {
        synchroniseNavigationControls()
    }

    func webView(
        _ webView: WKWebView,
        runJavaScriptAlertPanelWithMessage message: String,
        initiatedByFrame frame: WKFrameInfo,
        completionHandler: @escaping () -> Void
    ) {
        let alert = NSAlert()
        alert.messageText = "LifeLink"
        alert.informativeText = message
        alert.addButton(withTitle: "OK")
        alert.runModal()
        completionHandler()
    }

    func webView(
        _ webView: WKWebView,
        runJavaScriptConfirmPanelWithMessage message: String,
        initiatedByFrame frame: WKFrameInfo,
        completionHandler: @escaping (Bool) -> Void
    ) {
        let alert = NSAlert()
        alert.messageText = "LifeLink"
        alert.informativeText = message
        alert.addButton(withTitle: "Continue")
        alert.addButton(withTitle: "Cancel")
        completionHandler(alert.runModal() == .alertFirstButtonReturn)
    }

    func webView(
        _ webView: WKWebView,
        runJavaScriptTextInputPanelWithPrompt prompt: String,
        defaultText: String?,
        initiatedByFrame frame: WKFrameInfo,
        completionHandler: @escaping (String?) -> Void
    ) {
        let alert = NSAlert()
        alert.messageText = "LifeLink"
        alert.informativeText = prompt
        let input = NSTextField(string: defaultText ?? "")
        input.frame = NSRect(x: 0, y: 0, width: 320, height: 24)
        alert.accessoryView = input
        alert.addButton(withTitle: "Continue")
        alert.addButton(withTitle: "Cancel")
        completionHandler(alert.runModal() == .alertFirstButtonReturn ? input.stringValue : nil)
    }
}

@main
enum LifeLinkMac {
    static func main() {
        let application = NSApplication.shared
        application.setActivationPolicy(.regular)
        let delegate = LifeLinkAppDelegate()
        application.delegate = delegate
        application.run()
    }
}
