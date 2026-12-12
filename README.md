<p align="center">
  <img src="docs/images/turtle-desk.svg" width="72" height="72" alt="Turtle Desk icon">
</p>

<h1 align="center">Walter Revelio Trading Bot</h1>

<p align="center">A dark-mode Blazor workspace for replaying Turtle Breakout trades.</p>

<p align="center"><strong>C# · .NET 10 · Blazor Server · JSON storage</strong></p>

## 📈 Dashboard

![Turtle Desk dashboard with candlesticks, breakout levels, and color-coded trade markers](docs/images/dashboard.png)

Turtle Desk applies Revelio Trading’s published breakout rules to historical candles. It displays the breakout level, the 10-session low, and the active stop alongside simulated trades. The screenshot uses the built-in synthetic dataset. [Revelio Trading’s strategy walkthrough](https://www.youtube.com/watch?v=H_w4c63UF2c)

| Chart marker | Meaning |
| --- | --- |
| 🔵 Blue | Buy |
| 🟢 Green | Sell at a profit |
| 🔴 Red | Sell at a loss |
| ⚪ Gray | Break-even sell |

## 🧾 Trade ledger

![Trade ledger showing entry and exit prices, losing and winning returns, and stop reasons](docs/images/trade-ledger.png)

The replay permits **one open long position at a time**. The ledger records entry and exit times, prices, per-trade return, and exit reason. An open trade stays open at the end of the dataset.

## 🚀 Run locally

Install the .NET 10 SDK, then run:

```bash
git clone https://github.com/1x4x/walter-revelio-trading-bot.git
cd walter-revelio-trading-bot
dotnet run --launch-profile http
```

Open [localhost:5003](http://localhost:5003). The first launch seeds a synthetic demo. **Import JSON** and **Load demo** replace the active dataset in `Data/market.json`. The app recomputes trades from that file when it loads.

## 📂 Import candle data

Include 21–100,000 candles in a file up to 16 MB. Use `daily: true` for one candle per UTC date. For intraday data, set `daily: false`, use candle opening timestamps with explicit UTC offsets, and keep each candle within a 17:00 New York trading session. The snippet shows the structure of one candle.

```json
{
  "symbol": "EXAMPLE",
  "daily": true,
  "candles": [
    {"time": "2025-01-01T00:00:00Z", "open": 100, "high": 103, "low": 99, "close": 102}
  ]
}
```

## ⚙️ Replay rules

1. **Entry.** Buy when price exceeds the high of the previous 20 completed sessions. If the candle opens above that level, use the opening price.
2. **Exit.** Sell at the higher of the fixed stop two Wilder ATR(20) below entry and the low of the previous 10 completed sessions. A gap through an active stop fills at the open.
3. **Intrabar order.** If the entry candle also touches the stop, the replay assumes the entry happened first. It permits one entry per candle.

Returns exclude fees and slippage. This local app simulates historical fills. Exact signal parity with TradingView remains unverified.

