import Foundation

/// A release on the public downloads page.
struct AvailableUpdate: Equatable {
    let version: String
    let notes: String
    /// File name to download URL.
    let assets: [String: URL]
    let pageURL: URL?

    /// The Mac download: the zipped app.
    var macAsset: URL? { assets["NotchIsland-\(version).zip"] }
}

/// Finds newer versions on the public downloads repository, the same place people download
/// NotchIsland from. Uses GitHub's public API: no account or key.
enum Updates {
    static let repository = "lolziispolzi/notchisland-releases"
    static let latestURL = URL(string: "https://api.github.com/repos/\(repository)/releases/latest")!
    /// Checks at most this often.
    static let checkInterval: TimeInterval = 6 * 3600

    /// Reads GitHub's "latest release" reply. Nil if it can't be read.
    static func parse(_ data: Data) -> AvailableUpdate? {
        guard let json = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any],
              let tag = json["tag_name"] as? String
        else { return nil }
        if json["draft"] as? Bool == true || json["prerelease"] as? Bool == true { return nil }
        var assets: [String: URL] = [:]
        for asset in json["assets"] as? [[String: Any]] ?? [] {
            if let name = asset["name"] as? String, let link = asset["browser_download_url"] as? String, let url = URL(string: link) {
                assets[name] = url
            }
        }
        let version = tag.hasPrefix("v") || tag.hasPrefix("V") ? String(tag.dropFirst()) : tag
        return AvailableUpdate(version: version, notes: json["body"] as? String ?? "", assets: assets,
                               pageURL: (json["html_url"] as? String).flatMap(URL.init(string:)))
    }

    /// "1.0.10" is newer than "1.0.9". Anything that isn't a version is never newer.
    static func isNewer(_ candidate: String, than current: String) -> Bool {
        guard let a = numbers(candidate), let b = numbers(current) else { return false }
        for i in 0..<max(a.count, b.count) {
            let x = i < a.count ? a[i] : 0
            let y = i < b.count ? b[i] : 0
            if x != y { return x > y }
        }
        return false
    }

    private static func numbers(_ version: String) -> [Int]? {
        var text = version.trimmingCharacters(in: .whitespaces)
        if text.hasPrefix("v") || text.hasPrefix("V") { text.removeFirst() }
        let core = text.split(whereSeparator: { $0 == "-" || $0 == "+" }).first.map(String.init) ?? ""
        let parts = core.split(separator: ".", omittingEmptySubsequences: false).map { Int($0) }
        guard !parts.isEmpty, !parts.contains(where: { $0 == nil }) else { return nil }
        return parts.compactMap { $0 }
    }
}
