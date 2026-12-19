# TapSale.Domain

The domain of [TapSale](https://github.com/Real-TTX/TapSale), once for every app of it:

- `TapSale.Domain.Records` – the records and bodies of the app API (`docs/APP-API.md`: `SaleList`, `Category`, `Product`, `ProductVersion`, `Shift`, `Sale`,
  `SaleInput` …) and `RecordFormat` (their JSON, source-generated), `Moments` (how moments are kept and written)
- `TapSale.Domain.Selling` – `Money` (the one parser and formatter of amounts), `Currencies` (ISO 4217 with decimals, sign, names, notes, regions), `TaxRates` (the tax inside a price), `Barcodes`, `Receipt` (the rows of a receipt, for every printer),
  `SaleRules` (what a sale comes to, why it is refused, its cancellation, the shift it
  counts in), `ShiftRules` (the cash a drawer should hold), `ProductIcons`, `Limits`
- `TapSale.Domain.Reports` – `Report` (revenue, counts, by product, day, seller and shift), `Days` (a day in a time zone), `SaleCsv`
- `TapSale.Domain.Texts` – the few texts of the domain, German and English

Pure and trimmable: no files, no clock, no database, no reflection. Who takes it: TapSale's server (a project reference) and TapSale for Windows and macOS
([TapSaleDesktop](https://github.com/Real-TTX/TapSaleDesktop), the NuGet package from GitHub Packages). The Swift port in TapSale for iPhone and iPad
([TapSaleMobile](https://github.com/Real-TTX/TapSaleMobile)) passes the same fixtures (`Fixtures/*.json`: currencies, money, tax, barcodes, receipts, totals, reports, csv; the Swift package
`TapSaleFixtures` of this repository's `Package.swift`). The rules: MatDesign `docs/DOMAIN-PACKAGES.md`.
