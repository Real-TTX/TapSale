// swift-tools-version:5.9
// The shared fixtures of TapSale's domain for the Swift port (TapSale for iPhone and iPad): the cases of src/TapSale.Domain/Fixtures, which TapSale.Domain's
// tests pass too. Only the fixtures – the domain itself is C# (the NuGet package TapSale.Domain, MatDesign docs/DOMAIN-PACKAGES.md).
import PackageDescription

let package = Package(
    name: "TapSaleDomain",
    platforms: [.iOS(.v17), .macOS(.v13)],
    products: [
        .library(name: "TapSaleFixtures", targets: ["TapSaleFixtures"]),
    ],
    targets: [
        .target(
            name: "TapSaleFixtures",
            path: "src/TapSale.Domain",
            exclude: ["Records", "Selling", "Reports", "Texts", "TapSale.Domain.csproj", "README.md"],
            sources: ["Swift"],
            resources: [.copy("Fixtures")]
        ),
    ]
)
