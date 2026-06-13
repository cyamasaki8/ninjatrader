// Simple VWAP for NinjaTrader 8
// Does not require Order Flow+
// Resets daily session

using System;
using NinjaTrader.NinjaScript;
using NinjaTrader.Data;
using NinjaTrader.Gui.Tools;
using NinjaTrader.NinjaScript.Indicators;
using NinjaTrader.Gui;
using System.Windows.Media;  // ✅ Needed for Brushes

namespace NinjaTrader.NinjaScript.Indicators
{
    public class SimpleVWAP : Indicator
    {
        private double cumulativePV = 0;
        private double cumulativeVolume = 0;

        protected override void OnStateChange()
        {
            if (State == State.SetDefaults)
            {
                Description = "Simple daily VWAP without Order Flow+.";
                Name = "SimpleVWAP";
                Calculate = Calculate.OnBarClose;
                IsOverlay = true;
                AddPlot(Brushes.Orange, "VWAP");
            }
        }

        protected override void OnBarUpdate()
        {
            if (Bars == null || CurrentBar < 1)
                return;

            if (Bars.IsFirstBarOfSession)
            {
                cumulativePV = 0;
                cumulativeVolume = 0;
            }

            double typicalPrice = (High[0] + Low[0] + Close[0]) / 3;
            double volume = Volume[0];

            cumulativePV += typicalPrice * volume;
            cumulativeVolume += volume;

            double vwap = cumulativeVolume > 0 ? cumulativePV / cumulativeVolume : 0;

            Values[0][0] = vwap;
        }
    }
}

#region NinjaScript generated code. Neither change nor remove.

namespace NinjaTrader.NinjaScript.Indicators
{
public partial class Indicator : NinjaTrader.Gui.NinjaScript.IndicatorRenderBase
{
private SimpleVWAP[] cacheSimpleVWAP;
public SimpleVWAP SimpleVWAP()
{
return SimpleVWAP(Input);
}

public SimpleVWAP SimpleVWAP(ISeries<double> input)
{
if (cacheSimpleVWAP != null)
for (int idx = 0; idx < cacheSimpleVWAP.Length; idx++)
if (cacheSimpleVWAP[idx] != null &&  cacheSimpleVWAP[idx].EqualsInput(input))
return cacheSimpleVWAP[idx];
return CacheIndicator<SimpleVWAP>(new SimpleVWAP(), input, ref cacheSimpleVWAP);
}
}
}

namespace NinjaTrader.NinjaScript.MarketAnalyzerColumns
{
public partial class MarketAnalyzerColumn : MarketAnalyzerColumnBase
{
public Indicators.SimpleVWAP SimpleVWAP()
{
return indicator.SimpleVWAP(Input);
}

public Indicators.SimpleVWAP SimpleVWAP(ISeries<double> input )
{
return indicator.SimpleVWAP(input);
}
}
}

namespace NinjaTrader.NinjaScript.Strategies
{
public partial class Strategy : NinjaTrader.Gui.NinjaScript.StrategyRenderBase
{
public Indicators.SimpleVWAP SimpleVWAP()
{
return indicator.SimpleVWAP(Input);
}

public Indicators.SimpleVWAP SimpleVWAP(ISeries<double> input )
{
return indicator.SimpleVWAP(input);
}
}
}

#endregion

