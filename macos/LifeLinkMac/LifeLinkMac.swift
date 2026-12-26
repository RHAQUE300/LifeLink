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


}
