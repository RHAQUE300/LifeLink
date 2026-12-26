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
            source: "window.__LIFELINK_NATIVE_MAC__ = true; window.__LIFELINK_NATIVE_MAC_VPN__ = false;",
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
        case "lifelink.vpn.getStatus", "lifelink.vpn.connect", "lifelink.vpn.disconnect":
            publishVpnStatus(
                "unsupported",
                "LifeLink's independent native VPN connector is currently available on Windows only. No third-party VPN application is required or launched."
            )
        default:
            break
        }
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
