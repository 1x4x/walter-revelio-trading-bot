namespace TurtleDesk;

public record TurtleSetup(decimal? Breakout, decimal? Trail, decimal Atr, decimal? Average)
{
    public bool Confirmed(Candle bar) =>
        Breakout is decimal high && Average is decimal mean && Atr > 0 &&
        bar.Close > high && bar.Close > mean;
}

public sealed class TurtleSessions(bool daily)
{
    private static readonly TimeZoneInfo NewYork = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
    private readonly List<Candle> completed = [];
    private DateOnly? session;
    private Candle? current;
    private decimal atr;
    private TurtleSetup setup = new(null, null, 0, null);

    public TurtleSetup Add(Candle bar)
    {
        var date = daily ? bar.Time.UtcDateTime : TimeZoneInfo.ConvertTime(bar.Time, NewYork).DateTime.AddHours(-17);
        var day = DateOnly.FromDateTime(date);
        if (session != day)
        {
            if (current is not null)
            {
                decimal range = current.High - current.Low;
                if (completed.Count > 0)
                {
                    decimal previousClose = completed[^1].Close;
                    range = Math.Max(range, Math.Max(Math.Abs(current.High - previousClose), Math.Abs(current.Low - previousClose)));
                }

                completed.Add(current);
                atr = completed.Count <= 20 ? atr + range / 20 : (atr * 19 + range) / 20;
                setup = new(
                    completed.Count >= 20 ? completed.TakeLast(20).Max(c => c.High) : null,
                    completed.Count >= 10 ? completed.TakeLast(10).Min(c => c.Low) : null,
                    atr,
                    completed.Count >= 30 ? completed.TakeLast(30).Average(c => c.Close) : null);
                if (completed.Count > 30)
                    completed.RemoveAt(0);
            }
            session = day;
            current = bar;
        }
        else
        {
            var previous = current!;
            current = previous with { High = Math.Max(previous.High, bar.High), Low = Math.Min(previous.Low, bar.Low), Close = bar.Close };
        }
        return setup;
    }
}
