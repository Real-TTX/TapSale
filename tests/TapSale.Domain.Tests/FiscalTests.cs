using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using TapSale.Domain.Selling;

namespace TapSale.Domain.Tests;

/// <summary>What a security device (TSE) gets, by the examples of the DSFinV-K 2.4 (annex I), and the QR code of the receipt.</summary>
public sealed class FiscalTests
{
    [Fact]
    public void The_process_data_are_those_of_the_dsfinvk()
    {
        Assert.Equal("Beleg^100.00_0.00_0.00_0.00_0.00^100.00:Bar", FiscalRules.ProcessData(FiscalRules.Sale, FiscalRules.Amounts([(1900, 10000)]), 10000));
        Assert.Equal("Beleg^75.33_7.99_0.00_0.00_0.00^83.32:Bar", FiscalRules.ProcessData(FiscalRules.Sale, FiscalRules.Amounts([(1900, 7000), (700, 799), (1900, 533)]), 8332));
        Assert.Equal("Beleg^0.00_0.00_0.00_0.00_-100.00^-100.00:Bar", FiscalRules.ProcessData(FiscalRules.Sale, FiscalRules.Amounts([(null, -10000)]), -10000)); // money taken to the bank
        Assert.Equal("AVBelegabbruch^0.00_0.00_0.00_0.00_0.00^", FiscalRules.ProcessData(FiscalRules.Abort, new long[FiscalRules.Slots], 0));
        Assert.Equal("-0.05", FiscalRules.Amount(-5));
    }

    [Fact]
    public void Only_the_rates_of_germany()
    {
        Assert.All(new int?[] { null, 1900, 700 }, r => Assert.True(FiscalRules.IsAllowed(r)));
        Assert.All(new int?[] { 0, 810, 1600, 2000 }, r => Assert.False(FiscalRules.IsAllowed(r)));
        Assert.Equal((1, 2, 6), (FiscalRules.Key(1900), FiscalRules.Key(700), FiscalRules.Key(null)));
        Assert.Throws<ArgumentOutOfRangeException>(() => FiscalRules.Amounts([(810, 100)]));
    }

    [Fact]
    public void The_text_of_the_code_is_the_example_of_the_dsfinvk()
        => Assert.Equal("V0;AMA-2642;Kassenbeleg-V1;Beleg^4.05_3.00_0.00_0.00_0.00^7.05:Bar;13;44131;2019-11-22T11:29:48.000Z;2019-11-22T11:29:49.000Z;ecdsa-plain-SHA384;unixTime;SIG==;KEY==",
            FiscalRules.Code("AMA-2642", "Beleg^4.05_3.00_0.00_0.00_0.00^7.05:Bar", 13, 44131, Sample.At("2019-11-22T11:29:48Z"), Sample.At("2019-11-22T11:29:49Z"), "ecdsa-plain-SHA384", "unixTime", "SIG==", "KEY=="));

    private static readonly string[] Texts =
    [
        "A", "TapSale", "https://tapsale.rltx.de/Straße?x=1", new('7', 120), new('x', 213), new('€', 90), new('q', 1000),
        "V0;AMA-2642;Kassenbeleg-V1;Beleg^4.05_3.00_0.00_0.00_0.00^7.05:Bar;13;44131;2019-11-22T11:29:48.000Z;2019-11-22T11:29:49.000Z;ecdsa-plain-SHA384;unixTime;" +
        "K8zsZ6NjsBzo/Yd3Hba84aH3oT+c4Og5VcfJ7s6Dxz7UmAwtcKmzW16OkS/lm8pDE/37JHoRlYofUTLNF+9bY5Jv7C2P4nuEaHwlVarbiJs3bYlgQmIXQDZnf+8FhfBm;" +
        "BBXNYQErM4d9sk9Iy+0T6A4sdTocijml5X78Gq/At2uXTcs/3bZNNpyuHd+dpmY59yLh0xZcr9osHhkDAxsQumgjmtb3d9GIVnTaPCslEki84P1iHPiHKHfcszeQajPk3A==",
    ];

    private static string Rows(QrCode code) => string.Join('\n', Enumerable.Range(0, code.Size).Select(y => string.Concat(Enumerable.Range(0, code.Size).Select(x => code[x, y] ? '#' : '.'))));

    /// <summary>The same code in the browser (js/qr.js); that a camera reads it was looked at with a reader of its own (docs/TESTING.md).</summary>
    [Fact]
    public void Fixture_qr() => Fixture.Check("qr", new JsonObject
    {
        ["about"] = "QR codes of TapSale (TapSale.Domain QrCode): the version, the modules of a side and the SHA-256 of the rows ('#' dark, '.' light, a line feed between). Written by TapSale's tests; " +
                    "js/qr.js must give the same.",
        ["cases"] = Fixture.Array(Texts, text =>
        {
            var code = QrCode.Of(text);
            return new JsonObject { ["text"] = text, ["version"] = code.Version, ["size"] = code.Size, ["rows"] = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Rows(code)))) };
        }),
    });

    [Fact]
    public void A_text_that_is_too_long_is_refused()
    {
        Assert.Equal(40, QrCode.Of(new string('x', 2331)).Version);
        Assert.Throws<ArgumentException>(() => QrCode.Of(new string('x', 2332)));
    }

    /// <summary>To look at and to read with another program: <c>TAPSALE_QR=folder dotnet test --filter Show</c>.</summary>
    [Fact]
    public void Show()
    {
        if (Environment.GetEnvironmentVariable("TAPSALE_QR") is { Length: > 0 } folder)
        {
            for (var i = 0; i < Texts.Length; i++)
            {
                File.WriteAllText(Path.Combine(folder, $"qr{i}.txt"), Rows(QrCode.Of(Texts[i])));
                File.WriteAllText(Path.Combine(folder, $"qr{i}.expected"), Texts[i]);
            }
        }
    }
}
