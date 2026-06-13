#
This project is for scripts for indicators and strategies on the Ninja Trader 8 platform


# aAnchoredVWAP.cs
Four Anchored VWAPs that auto-reset daily at each session open:

🟠 ASIA — 00:00 UTC (Globex rollover / Tokyo)
🔵EUROPE — 08:00 UTC (European cash open)
🟢 USA — 15:30 UTC (US cash open / 9:30 ET)
🟢 USA PD — Previous day US session (anchored from yesterday's 15:30)

Each session AVWAP only appears when its session has started today.
No stale data from yesterday bleeding into the morning.