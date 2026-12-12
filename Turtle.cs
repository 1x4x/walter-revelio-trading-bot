using System.Text.Json;

namespace TurtleDesk;

public record Candle(DateTimeOffset Time, decimal Open, decimal High, decimal Low, decimal Close);
public record Market(string Symbol, bool Daily, Candle[] Candles);
public record Trade(int EntryIndex, decimal Entry, int? ExitIndex = null, decimal? Exit = null, string? Reason = null)
{
    public decimal? Return => (Exit / Entry - 1) * 100;
}
public record Levels(decimal? Breakout, decimal? Trail, decimal? Stop);
public record Replay(Levels[] Levels, Trade[] Trades);

public static class Turtle
{
    private static readonly TimeZoneInfo NewYork = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");

    public static Replay Run(Market market)
    {
        var candles = market.Candles;
        var levels = new Levels[candles.Length];
        var trades = new List<Trade>();
        var sessions = new List<Candle>();
        Trade? position = null;
        Candle? current = null;
        DateOnly? session = null;
        decimal atr = 0, fixedStop = 0;
        decimal? breakout = null, trail = null;

        for (int i = 0; i < candles.Length; i++)
        {
            var bar = candles[i];
            var local = TimeZoneInfo.ConvertTime(bar.Time, NewYork);
            var day = DateOnly.FromDateTime(market.Daily ? bar.Time.UtcDateTime : local.DateTime.AddHours(-17));
            if (session != day)
            {
                if (current is not null)
                {
                    decimal range = current.High - current.Low;
                    if (sessions.Count > 0)
                    {
                        decimal previousClose = sessions[^1].Close;
                        range = Math.Max(range, Math.Max(Math.Abs(current.High - previousClose), Math.Abs(current.Low - previousClose)));
                    }
                    sessions.Add(current);
                    atr = sessions.Count <= 20 ? atr + range / 20 : (atr * 19 + range) / 20;
                    if (sessions.Count >= 20)
                        breakout = sessions.TakeLast(20).Max(c => c.High);
                    if (sessions.Count >= 10)
                        trail = sessions.TakeLast(10).Min(c => c.Low);
                }
                session = day;
                current = bar;
            }
            else
            {
                var previous = current!;
                current = previous with { High = Math.Max(previous.High, bar.High), Low = Math.Min(previous.Low, bar.Low), Close = bar.Close };
            }

            bool entered = false;
            if (position is null && breakout is decimal threshold && bar.High > threshold && atr > 0)
            {
                decimal entry = Math.Max(bar.Open, threshold);
                position = new Trade(i, entry);
                fixedStop = entry - 2 * atr;
                entered = true;
            }

            decimal? stop = position is null ? null : Math.Max(fixedStop, trail ?? fixedStop);
            levels[i] = new Levels(breakout, trail, stop);
            if (position is not null && stop is decimal stopPrice && bar.Low <= stopPrice)
            {
                // For an ambiguous entry bar, model the stop being reached after the buy.
                decimal fill = entered && bar.Open < position.Entry ? stopPrice : Math.Min(bar.Open, stopPrice);
                trades.Add(position with
                {
                    ExitIndex = i,
                    Exit = fill,
                    Reason = fixedStop >= (trail ?? fixedStop) ? "ATR stop" : "Channel stop"
                });
                position = null;
            }
        }

        if (position is not null)
            trades.Add(position);

        return new Replay(levels, trades.ToArray());
    }
}

public sealed class MarketStore(IWebHostEnvironment environment)
{
    public const int Limit = 16 * 1024 * 1024;
    private readonly string path = Path.Combine(environment.ContentRootPath, "Data", "market.json");
    private readonly SemaphoreSlim gate = new(1, 1);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public async Task<Market> ReadAsync()
    {
        await gate.WaitAsync();
        try
        {
            if (!File.Exists(path))
                await WriteAsync(Demo());
            await using var stream = File.OpenRead(path);
            return await ParseAsync(stream);
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task SaveAsync(Market market)
    {
        await gate.WaitAsync();
        try { await WriteAsync(market); }
        finally { gate.Release(); }
    }

    private async Task WriteAsync(Market market)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + ".tmp";
        try
        {
            await using (var stream = File.Create(temporary))
                await JsonSerializer.SerializeAsync(stream, market, Json);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    public static async Task<Market> ParseAsync(Stream stream)
    {
        var market = await JsonSerializer.DeserializeAsync<Market>(stream, Json);
        if (market is null || string.IsNullOrWhiteSpace(market.Symbol) || market.Symbol.Length > 40 ||
            market.Candles is null || market.Candles.Length is < 21 or > 100_000)
            throw new InvalidDataException("Provide a symbol and between 21 and 100,000 candles.");

        if (market.Candles.Any(c => c is null || c.Time.Year < 1900 || c.Low < 0.000000000001m ||
            c.High > 1_000_000_000_000m || c.High < Math.Max(c.Open, c.Close) ||
            c.Low > Math.Min(c.Open, c.Close)))
            throw new InvalidDataException("Every candle needs a timestamp and valid positive OHLC prices.");

        var candles = market.Candles.OrderBy(c => c.Time).ToArray();
        for (int i = 1; i < candles.Length; i++)
        {
            if (candles[i].Time == candles[i - 1].Time ||
                (market.Daily && candles[i].Time.UtcDateTime.Date == candles[i - 1].Time.UtcDateTime.Date))
                throw new InvalidDataException("Use unique timestamps and one candle per UTC date for daily data.");
        }

        return market with { Symbol = market.Symbol.Trim(), Candles = candles };
    }

    public static Market Demo()
    {
        var random = new Random(516);
        var candles = new Candle[150];
        decimal close = 111;
        for (int i = 0; i < candles.Length; i++)
        {
            decimal drift = i switch
            {
                < 25 => 0.06m, < 47 => 0.85m, < 60 => -0.75m,
                < 69 => 1.65m, < 80 => -1.05m, < 110 => 1.05m,
                < 127 => -0.8m, _ => 0.35m
            };
            decimal open = close;
            close = Math.Round(open + drift + (decimal)(random.NextDouble() - .5) * 1.7m, 2);
            candles[i] = new Candle(new DateTimeOffset(2025, 6, 1, 0, 0, 0, TimeSpan.Zero).AddDays(i),
                open, Math.Max(open, close) + random.Next(20, 115) / 100m,
                Math.Min(open, close) - random.Next(20, 125) / 100m, close);
        }
        return new Market("DEMO", true, candles);
    }
}
