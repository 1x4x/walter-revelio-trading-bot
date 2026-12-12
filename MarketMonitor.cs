namespace TurtleDesk;

public sealed record MarketMonitor(string Slug, string Name)
{
    public static IReadOnlyList<MarketMonitor> All { get; } =
    [
        new("sp500", "S&P 500"),
        new("nasdaq", "Nasdaq"),
        new("gold", "Gold"),
        new("silver", "Silver"),
        new("bitcoin", "Bitcoin")
    ];
}
