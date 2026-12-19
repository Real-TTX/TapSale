using TapSale.Domain.Texts;

namespace TapSale.Domain.Selling;

/// <summary>
/// A currency of a sale list. An amount is a whole number of its smallest unit everywhere (the records say "cents" for every one): <c>350</c> is 3.50 €, 350 ¥ and
/// 0.350 Kuwaiti dinars, by <see cref="Digits"/>.
/// </summary>
/// <param name="Code">ISO 4217, three capital letters.</param>
/// <param name="Digits">How many decimals its amounts have: 0, 2 or 3. Part of the contract: it never changes for a code, because the amounts kept would mean something else.</param>
/// <param name="Sign">What stands beside an amount; not always of one currency alone (<c>$</c>), so where several meet the code is said too.</param>
/// <param name="German">Its name in German.</param>
/// <param name="English">Its name in English.</param>
/// <param name="Notes">Four amounts to take cash with one tap, in whole units, the smallest first.</param>
/// <param name="Regions">The countries and regions that use it, ISO 3166, with spaces between them.</param>
public sealed record Currency(string Code, int Digits, string Sign, string German, string English, IReadOnlyList<int> Notes, string Regions)
{
    /// <summary>One whole unit in the smallest one: 100 for the euro, 1 for the yen.</summary>
    public long Unit { get; } = Digits switch { 0 => 1, 3 => 1000, _ => 100 };

    public string Name(string? language) => DomainTexts.IsGerman(language) ? German : English;
}

/// <summary>
/// The currencies a sale list can have: those of the countries and regions an app is offered in. The decimals are those of ISO 4217, and none where fractions are gone from
/// the prices of a country (forint, rupiah, New Taiwan dollar …): a till is typed into all day. A currency that is missing can be added; one that is here keeps its code and
/// its decimals for good.
/// </summary>
public static class Currencies
{
    /// <summary>The currency of a list that names none: every list from before there was a choice.</summary>
    public const string Default = "EUR";

    /// <summary>Every currency, by its code.</summary>
    public static IReadOnlyList<Currency> All { get; } =
    [
        new("AED", 2, "AED", "VAE-Dirham", "United Arab Emirates Dirham", [10, 20, 50, 100], "AE"),
        new("AFN", 0, "AFN", "Afghanischer Afghani", "Afghan Afghani", [50, 100, 500, 1000], "AF"),
        new("ALL", 0, "ALL", "Albanischer Lek", "Albanian Lek", [200, 500, 1000, 2000], "AL"),
        new("AMD", 0, "֏", "Armenischer Dram", "Armenian Dram", [1000, 5000, 10000, 20000], "AM"),
        new("AOA", 2, "Kz", "Angolanischer Kwanza", "Angolan Kwanza", [500, 1000, 2000, 5000], "AO"),
        new("ARS", 2, "$", "Argentinischer Peso", "Argentine Peso", [1000, 2000, 10000, 20000], "AR"),
        new("AUD", 2, "$", "Australischer Dollar", "Australian Dollar", [5, 10, 20, 50], "AU CC CX HM KI NF NR TV"),
        new("AWG", 2, "AWG", "Aruba-Florin", "Aruban Florin", [10, 25, 50, 100], "AW"),
        new("AZN", 2, "₼", "Aserbaidschan-Manat", "Azerbaijani Manat", [5, 10, 20, 50], "AZ"),
        new("BAM", 2, "KM", "Konvertible Mark Bosnien und Herzegowina", "Bosnia-Herzegovina Convertible Mark", [10, 20, 50, 100], "BA"),
        new("BBD", 2, "$", "Barbados-Dollar", "Barbadian Dollar", [5, 10, 20, 50], "BB"),
        new("BDT", 2, "৳", "Bangladesch-Taka", "Bangladeshi Taka", [50, 100, 500, 1000], "BD"),
        new("BHD", 3, "BHD", "Bahrain-Dinar", "Bahraini Dinar", [1, 5, 10, 20], "BH"),
        new("BIF", 0, "BIF", "Burundi-Franc", "Burundian Franc", [1000, 2000, 5000, 10000], "BI"),
        new("BMD", 2, "$", "Bermuda-Dollar", "Bermudan Dollar", [5, 10, 20, 50], "BM"),
        new("BND", 2, "$", "Brunei-Dollar", "Brunei Dollar", [5, 10, 50, 100], "BN"),
        new("BOB", 2, "Bs", "Bolivianischer Boliviano", "Bolivian Boliviano", [10, 20, 50, 100], "BO"),
        new("BRL", 2, "R$", "Brasilianischer Real", "Brazilian Real", [10, 20, 50, 100], "BR"),
        new("BSD", 2, "$", "Bahamas-Dollar", "Bahamian Dollar", [5, 10, 20, 50], "BS"),
        new("BTN", 2, "BTN", "Bhutan-Ngultrum", "Bhutanese Ngultrum", [50, 100, 500, 1000], "BT"),
        new("BWP", 2, "P", "Botswanischer Pula", "Botswanan Pula", [10, 20, 50, 100], "BW"),
        new("BYN", 2, "BYN", "Belarussischer Rubel", "Belarusian Ruble", [5, 10, 20, 50], "BY"),
        new("BZD", 2, "$", "Belize-Dollar", "Belize Dollar", [5, 10, 20, 50], "BZ"),
        new("CAD", 2, "$", "Kanadischer Dollar", "Canadian Dollar", [5, 10, 20, 50], "CA"),
        new("CDF", 0, "CDF", "Kongo-Franc", "Congolese Franc", [1000, 5000, 10000, 20000], "CD"),
        new("CHF", 2, "CHF", "Schweizer Franken", "Swiss Franc", [10, 20, 50, 100], "CH LI"),
        new("CLP", 0, "$", "Chilenischer Peso", "Chilean Peso", [1000, 2000, 5000, 10000], "CL"),
        new("CNY", 2, "¥", "Chinesischer Yuan", "Chinese Yuan", [10, 20, 50, 100], "CN"),
        new("COP", 0, "$", "Kolumbianischer Peso", "Colombian Peso", [5000, 10000, 20000, 50000], "CO"),
        new("CRC", 0, "₡", "Costa-Rica-Colón", "Costa Rican Colón", [1000, 2000, 5000, 10000], "CR"),
        new("CVE", 2, "CVE", "Cabo-Verde-Escudo", "Cape Verdean Escudo", [200, 500, 1000, 2000], "CV"),
        new("CZK", 2, "Kč", "Tschechische Krone", "Czech Koruna", [100, 200, 500, 1000], "CZ"),
        new("DJF", 0, "DJF", "Dschibuti-Franc", "Djiboutian Franc", [1000, 2000, 5000, 10000], "DJ"),
        new("DKK", 2, "kr", "Dänische Krone", "Danish Krone", [50, 100, 200, 500], "DK FO GL"),
        new("DOP", 2, "$", "Dominikanischer Peso", "Dominican Peso", [100, 200, 500, 1000], "DO"),
        new("DZD", 2, "DZD", "Algerischer Dinar", "Algerian Dinar", [200, 500, 1000, 2000], "DZ"),
        new("EGP", 2, "E£", "Ägyptisches Pfund", "Egyptian Pound", [20, 50, 100, 200], "EG"),
        new("ERN", 2, "ERN", "Eritreischer Nakfa", "Eritrean Nakfa", [10, 20, 50, 100], "ER"),
        new("ETB", 2, "ETB", "Äthiopischer Birr", "Ethiopian Birr", [10, 50, 100, 200], "ET"),
        new("EUR", 2, "€", "Euro", "Euro", [5, 10, 20, 50], "AD AT AX BE BG BL CY DE EE ES FI FR GF GP GR HR IE IT LT LU LV MC ME MF MQ MT NL PM PT RE SI SK SM TF VA XK YT"),
        new("FJD", 2, "$", "Fidschi-Dollar", "Fijian Dollar", [5, 10, 20, 50], "FJ"),
        new("FKP", 2, "£", "Falkland-Pfund", "Falkland Islands Pound", [5, 10, 20, 50], "FK"),
        new("GBP", 2, "£", "Britisches Pfund", "British Pound", [5, 10, 20, 50], "GB GG GS IM JE"),
        new("GEL", 2, "₾", "Georgischer Lari", "Georgian Lari", [5, 10, 20, 50], "GE"),
        new("GHS", 2, "GH₵", "Ghanaischer Cedi", "Ghanaian Cedi", [10, 20, 50, 100], "GH"),
        new("GIP", 2, "£", "Gibraltar-Pfund", "Gibraltar Pound", [5, 10, 20, 50], "GI"),
        new("GMD", 2, "GMD", "Gambia-Dalasi", "Gambian Dalasi", [20, 50, 100, 200], "GM"),
        new("GNF", 0, "FG", "Guinea-Franc", "Guinean Franc", [2000, 5000, 10000, 20000], "GN"),
        new("GTQ", 2, "Q", "Guatemaltekischer Quetzal", "Guatemalan Quetzal", [10, 20, 50, 100], "GT"),
        new("GYD", 0, "$", "Guyana-Dollar", "Guyanaese Dollar", [500, 1000, 2000, 5000], "GY"),
        new("HKD", 2, "$", "Hongkong-Dollar", "Hong Kong Dollar", [20, 50, 100, 500], "HK"),
        new("HNL", 2, "L", "Honduras-Lempira", "Honduran Lempira", [50, 100, 200, 500], "HN"),
        new("HTG", 2, "HTG", "Haitianische Gourde", "Haitian Gourde", [50, 100, 250, 500], "HT"),
        new("HUF", 0, "Ft", "Ungarischer Forint", "Hungarian Forint", [1000, 2000, 5000, 10000], "HU"),
        new("IDR", 0, "Rp", "Indonesische Rupiah", "Indonesian Rupiah", [10000, 20000, 50000, 100000], "ID"),
        new("ILS", 2, "₪", "Israelischer Neuer Schekel", "Israeli New Shekel", [20, 50, 100, 200], "IL PS"),
        new("INR", 2, "₹", "Indische Rupie", "Indian Rupee", [50, 100, 200, 500], "IN"),
        new("IQD", 0, "IQD", "Irakischer Dinar", "Iraqi Dinar", [1000, 5000, 10000, 25000], "IQ"),
        new("ISK", 0, "kr", "Isländische Krone", "Icelandic Króna", [500, 1000, 5000, 10000], "IS"),
        new("JMD", 2, "$", "Jamaika-Dollar", "Jamaican Dollar", [100, 500, 1000, 2000], "JM"),
        new("JOD", 3, "JOD", "Jordanischer Dinar", "Jordanian Dinar", [1, 5, 10, 20], "JO"),
        new("JPY", 0, "¥", "Japanischer Yen", "Japanese Yen", [500, 1000, 5000, 10000], "JP"),
        new("KES", 2, "KES", "Kenia-Schilling", "Kenyan Shilling", [100, 200, 500, 1000], "KE"),
        new("KGS", 2, "KGS", "Kirgisischer Som", "Kyrgyz Som", [100, 200, 500, 1000], "KG"),
        new("KHR", 0, "៛", "Kambodschanischer Riel", "Cambodian Riel", [5000, 10000, 20000, 50000], "KH"),
        new("KMF", 0, "CF", "Komoren-Franc", "Comorian Franc", [1000, 2000, 5000, 10000], "KM"),
        new("KRW", 0, "₩", "Südkoreanischer Won", "South Korean Won", [1000, 5000, 10000, 50000], "KR"),
        new("KWD", 3, "KWD", "Kuwait-Dinar", "Kuwaiti Dinar", [1, 5, 10, 20], "KW"),
        new("KYD", 2, "$", "Kaiman-Dollar", "Cayman Islands Dollar", [5, 10, 25, 50], "KY"),
        new("KZT", 0, "₸", "Kasachischer Tenge", "Kazakhstani Tenge", [1000, 2000, 5000, 10000], "KZ"),
        new("LAK", 0, "₭", "Laotischer Kip", "Laotian Kip", [10000, 20000, 50000, 100000], "LA"),
        new("LBP", 0, "L£", "Libanesisches Pfund", "Lebanese Pound", [10000, 20000, 50000, 100000], "LB"),
        new("LKR", 2, "Rs", "Sri-Lanka-Rupie", "Sri Lankan Rupee", [100, 500, 1000, 5000], "LK"),
        new("LRD", 2, "$", "Liberianischer Dollar", "Liberian Dollar", [50, 100, 500, 1000], "LR"),
        new("LSL", 2, "LSL", "Lesothischer Loti", "Lesotho Loti", [20, 50, 100, 200], "LS"),
        new("LYD", 3, "LYD", "Libyscher Dinar", "Libyan Dinar", [5, 10, 20, 50], "LY"),
        new("MAD", 2, "MAD", "Marokkanischer Dirham", "Moroccan Dirham", [20, 50, 100, 200], "MA"),
        new("MDL", 2, "MDL", "Moldau-Leu", "Moldovan Leu", [20, 50, 100, 200], "MD"),
        new("MGA", 0, "Ar", "Madagaskar-Ariary", "Malagasy Ariary", [2000, 5000, 10000, 20000], "MG"),
        new("MKD", 2, "MKD", "Mazedonischer Denar", "Macedonian Denar", [100, 200, 500, 1000], "MK"),
        new("MMK", 0, "K", "Myanmarischer Kyat", "Myanmar Kyat", [1000, 5000, 10000, 20000], "MM"),
        new("MNT", 0, "₮", "Mongolischer Tögrög", "Mongolian Tugrik", [1000, 5000, 10000, 20000], "MN"),
        new("MOP", 2, "MOP", "Macao-Pataca", "Macanese Pataca", [20, 50, 100, 500], "MO"),
        new("MRU", 2, "MRU", "Mauretanischer Ouguiya", "Mauritanian Ouguiya", [50, 100, 200, 500], "MR"),
        new("MUR", 2, "Rs", "Mauritius-Rupie", "Mauritian Rupee", [100, 200, 500, 1000], "MU"),
        new("MVR", 2, "MVR", "Malediven-Rufiyaa", "Maldivian Rufiyaa", [50, 100, 500, 1000], "MV"),
        new("MWK", 2, "MWK", "Malawi-Kwacha", "Malawian Kwacha", [500, 1000, 2000, 5000], "MW"),
        new("MXN", 2, "$", "Mexikanischer Peso", "Mexican Peso", [50, 100, 200, 500], "MX"),
        new("MYR", 2, "RM", "Malaysischer Ringgit", "Malaysian Ringgit", [5, 10, 20, 50], "MY"),
        new("MZN", 2, "MZN", "Mosambikanischer Metical", "Mozambican Metical", [100, 200, 500, 1000], "MZ"),
        new("NAD", 2, "$", "Namibia-Dollar", "Namibian Dollar", [20, 50, 100, 200], "NA"),
        new("NGN", 2, "₦", "Nigerianischer Naira", "Nigerian Naira", [100, 200, 500, 1000], "NG"),
        new("NIO", 2, "C$", "Nicaragua-Córdoba", "Nicaraguan Córdoba", [50, 100, 200, 500], "NI"),
        new("NOK", 2, "kr", "Norwegische Krone", "Norwegian Krone", [50, 100, 200, 500], "BV NO SJ"),
        new("NPR", 2, "Rs", "Nepalesische Rupie", "Nepalese Rupee", [50, 100, 500, 1000], "NP"),
        new("NZD", 2, "$", "Neuseeland-Dollar", "New Zealand Dollar", [5, 10, 20, 50], "CK NU NZ PN TK"),
        new("OMR", 3, "OMR", "Omanischer Rial", "Omani Rial", [1, 5, 10, 20], "OM"),
        new("PAB", 2, "PAB", "Panamaischer Balboa", "Panamanian Balboa", [5, 10, 20, 50], "PA"),
        new("PEN", 2, "PEN", "Peruanischer Sol", "Peruvian Sol", [10, 20, 50, 100], "PE"),
        new("PGK", 2, "PGK", "Papua-neuguineischer Kina", "Papua New Guinean Kina", [10, 20, 50, 100], "PG"),
        new("PHP", 2, "₱", "Philippinischer Peso", "Philippine Peso", [50, 100, 500, 1000], "PH"),
        new("PKR", 0, "Rs", "Pakistanische Rupie", "Pakistani Rupee", [100, 500, 1000, 5000], "PK"),
        new("PLN", 2, "zł", "Polnischer Złoty", "Polish Zloty", [10, 20, 50, 100], "PL"),
        new("PYG", 0, "₲", "Paraguayischer Guaraní", "Paraguayan Guarani", [10000, 20000, 50000, 100000], "PY"),
        new("QAR", 2, "QAR", "Katar-Riyal", "Qatari Riyal", [10, 50, 100, 200], "QA"),
        new("RON", 2, "lei", "Rumänischer Leu", "Romanian Leu", [10, 50, 100, 200], "RO"),
        new("RSD", 0, "RSD", "Serbischer Dinar", "Serbian Dinar", [200, 500, 1000, 2000], "RS"),
        new("RUB", 2, "₽", "Russischer Rubel", "Russian Ruble", [100, 500, 1000, 5000], "RU"),
        new("RWF", 0, "RF", "Ruanda-Franc", "Rwandan Franc", [500, 1000, 2000, 5000], "RW"),
        new("SAR", 2, "SAR", "Saudi-Rial", "Saudi Riyal", [10, 50, 100, 200], "SA"),
        new("SBD", 2, "$", "Salomonen-Dollar", "Solomon Islands Dollar", [10, 20, 50, 100], "SB"),
        new("SCR", 2, "SCR", "Seychellen-Rupie", "Seychellois Rupee", [25, 50, 100, 500], "SC"),
        new("SEK", 2, "kr", "Schwedische Krone", "Swedish Krona", [50, 100, 200, 500], "SE"),
        new("SGD", 2, "$", "Singapur-Dollar", "Singapore Dollar", [5, 10, 50, 100], "SG"),
        new("SHP", 2, "£", "St.-Helena-Pfund", "St. Helena Pound", [5, 10, 20, 50], "SH"),
        new("SLE", 2, "SLE", "Sierra-leonischer Leone", "Sierra Leonean Leone", [2, 5, 10, 20], "SL"),
        new("SOS", 0, "SOS", "Somalia-Schilling", "Somali Shilling", [1000, 5000, 10000, 20000], "SO"),
        new("SRD", 2, "$", "Suriname-Dollar", "Surinamese Dollar", [50, 100, 200, 500], "SR"),
        new("SSP", 2, "£", "Südsudanesisches Pfund", "South Sudanese Pound", [50, 100, 500, 1000], "SS"),
        new("STN", 2, "Db", "São-toméischer Dobra", "São Tomé & Príncipe Dobra", [20, 50, 100, 200], "ST"),
        new("SZL", 2, "SZL", "Eswatinischer Lilangeni", "Swazi Lilangeni", [20, 50, 100, 200], "SZ"),
        new("THB", 2, "฿", "Thailändischer Baht", "Thai Baht", [20, 100, 500, 1000], "TH"),
        new("TJS", 2, "TJS", "Tadschikistan-Somoni", "Tajikistani Somoni", [10, 20, 50, 100], "TJ"),
        new("TMT", 2, "TMT", "Turkmenistan-Manat", "Turkmenistani Manat", [10, 20, 50, 100], "TM"),
        new("TND", 3, "TND", "Tunesischer Dinar", "Tunisian Dinar", [5, 10, 20, 50], "TN"),
        new("TOP", 2, "T$", "Tongaischer Paʻanga", "Tongan Paʻanga", [5, 10, 20, 50], "TO"),
        new("TRY", 2, "₺", "Türkische Lira", "Turkish Lira", [20, 50, 100, 200], "TR"),
        new("TTD", 2, "$", "Trinidad-und-Tobago-Dollar", "Trinidad & Tobago Dollar", [10, 20, 50, 100], "TT"),
        new("TWD", 0, "$", "Neuer Taiwan-Dollar", "New Taiwan Dollar", [100, 200, 500, 1000], "TW"),
        new("TZS", 0, "TZS", "Tansania-Schilling", "Tanzanian Shilling", [1000, 2000, 5000, 10000], "TZ"),
        new("UAH", 2, "₴", "Ukrainische Hrywnja", "Ukrainian Hryvnia", [50, 100, 200, 500], "UA"),
        new("UGX", 0, "UGX", "Uganda-Schilling", "Ugandan Shilling", [5000, 10000, 20000, 50000], "UG"),
        new("USD", 2, "$", "US-Dollar", "US Dollar", [5, 10, 20, 50], "AS BQ EC FM GU IO MH MP PR PW SV TC TL UM US VG VI"),
        new("UYU", 2, "$", "Uruguayischer Peso", "Uruguayan Peso", [100, 200, 500, 1000], "UY"),
        new("UZS", 0, "UZS", "Usbekistan-Sum", "Uzbekistani Som", [10000, 20000, 50000, 100000], "UZ"),
        new("VES", 2, "VES", "Venezolanischer Bolívar", "Venezuelan Bolívar", [50, 100, 200, 500], "VE"),
        new("VND", 0, "₫", "Vietnamesischer Dong", "Vietnamese Dong", [50000, 100000, 200000, 500000], "VN"),
        new("VUV", 0, "VUV", "Vanuatu-Vatu", "Vanuatu Vatu", [500, 1000, 2000, 5000], "VU"),
        new("WST", 2, "WST", "Samoanischer Tala", "Samoan Tala", [10, 20, 50, 100], "WS"),
        new("XAF", 0, "FCFA", "CFA-Franc (BEAC)", "Central African CFA Franc", [1000, 2000, 5000, 10000], "CF CG CM GA GQ TD"),
        new("XCD", 2, "$", "Ostkaribischer Dollar", "East Caribbean Dollar", [10, 20, 50, 100], "AG AI DM GD KN LC MS VC"),
        new("XCG", 2, "XCG", "Karibischer Gulden", "Caribbean Guilder", [10, 20, 50, 100], "CW SX"),
        new("XOF", 0, "CFA", "CFA-Franc (BCEAO)", "West African CFA Franc", [1000, 2000, 5000, 10000], "BF BJ CI GW ML NE SN TG"),
        new("XPF", 0, "CFPF", "CFP-Franc", "CFP Franc", [500, 1000, 5000, 10000], "NC PF WF"),
        new("YER", 0, "YER", "Jemen-Rial", "Yemeni Rial", [100, 200, 500, 1000], "YE"),
        new("ZAR", 2, "R", "Südafrikanischer Rand", "South African Rand", [20, 50, 100, 200], "ZA"),
        new("ZMW", 2, "ZK", "Sambischer Kwacha", "Zambian Kwacha", [20, 50, 100, 200], "ZM"),
        new("ZWG", 2, "ZWG", "Simbabwe-Gold", "Zimbabwean Gold", [10, 20, 50, 100], "ZW"),
    ];

    private static readonly Dictionary<string, Currency> ByCode = All.ToDictionary(c => c.Code, StringComparer.Ordinal);

    private static readonly Dictionary<string, Currency> ByRegion = All.SelectMany(c => c.Regions.Split(' '), (c, region) => (c, region)).ToDictionary(x => x.region, x => x.c, StringComparer.Ordinal);

    /// <summary>The currency of a code, as it is written (<c>EUR</c>); null when there is none.</summary>
    public static Currency? Find(string? code) => code is not null && ByCode.TryGetValue(code, out var found) ? found : null;

    /// <summary>The currency of a list. A code this version does not know yet (a newer server) has two decimals and is its own sign.</summary>
    public static Currency Of(string? code)
        => string.IsNullOrWhiteSpace(code) ? ByCode[Default] : Find(code) ?? new Currency(code, 2, code, code, code, ByCode[Default].Notes, string.Empty);

    /// <summary>The currency of a country or region (<c>CH</c>: the franc), to begin a list with; null when it is unknown.</summary>
    public static Currency? OfRegion(string? region) => region is not null && ByRegion.TryGetValue(region.ToUpperInvariant(), out var found) ? found : null;

    /// <summary>
    /// Whether a list may get another currency. Never once something was sold or a shift was opened: those amounts were taken in the old one. And between currencies with
    /// another number of decimals only while it has no product: its prices would mean something else.
    /// </summary>
    public static bool CanChange(Currency from, Currency to, bool hasSalesOrShifts, bool hasProducts)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        return from.Code == to.Code || (!hasSalesOrShifts && (!hasProducts || from.Digits == to.Digits));
    }
}
