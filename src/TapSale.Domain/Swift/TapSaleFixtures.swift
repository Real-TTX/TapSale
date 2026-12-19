import Foundation

/// The shared fixtures of TapSale's domain (the JSON files in `src/TapSale.Domain/Fixtures`), for the Swift port of money, sales, shifts, reports and the CSV
/// (TapSale for iPhone and iPad, Real-TTX/TapSaleMobile): the same cases TapSale.Domain's tests pass. Taken by the commit of a published version of TapSale.Domain.
public enum TapSaleFixtures {
    /// The bytes of a fixture: `currencies`, `money`, `tax`, `barcodes`, `receipts`, `totals`, `reports`, `csv`.
    public static func data(_ name: String) throws -> Data {
        guard let url = Bundle.module.url(forResource: name, withExtension: "json", subdirectory: "Fixtures") else {
            throw CocoaError(.fileNoSuchFile, userInfo: [NSFilePathErrorKey: "Fixtures/\(name).json"])
        }
        return try Data(contentsOf: url)
    }
}
