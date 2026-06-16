// aVolDelta.cs — NinjaTrader 8
// Port of "Bulls vs Bears Δ Volume [CE]" (Pine Script v6, © cyamactive8)
//
// Volume delta approximation method:
//   Each bar's volume is split proportionally based on where close landed
//   within the bar's high-low range.
//     buyFrac = high == low ? 0.5 : (close - low) / (high - low)
//     bulls   = volume × buyFrac        — estimated ask-side volume
//     bears   = volume × (1 − buyFrac)  — estimated bid-side volume
//     delta   = bulls − bears
//
// This is an approximation — true delta requires tick-level data.
// For ES/NQ futures it is directionally reliable on 5m+ timeframes.

#region Using declarations
using System;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Windows.Media;
using NinjaTrader.Gui;
using NinjaTrader.Gui.Chart;
using NinjaTrader.NinjaScript;
using NinjaTrader.NinjaScript.DrawingTools;
using NinjaTrader.NinjaScript.Indicators;
using NinjaTrader.Data;
#endregion

namespace NinjaTrader.NinjaScript.Indicators
{
    public class aVolDelta : Indicator
    {
        // ── Plot indices ──────────────────────────────────────────────
        private const int DELTA  = 0;
        private const int VOLSMA = 1;

        // ── Dynamic bar brushes (frozen for thread safety) ────────────
        private SolidColorBrush _bullBrush;
        private SolidColorBrush _bearBrush;

        protected override void OnStateChange()
        {
            if (State == State.SetDefaults)
            {
                Name                     = "aVolDelta";
                Description              = "Volume delta: bulls (ask-side) vs bears (bid-side) histogram with volume SMA. Port of Bulls vs Bears Δ Vol [CE] (Pine Script v6).";
                Calculate                = Calculate.OnBarClose;
                IsOverlay                = false;
                IsSuspendedWhileInactive = true;
                ScaleJustification       = ScaleJustification.Right;

                VolAvgPeriod = 20;

                // Delta histogram — color overridden per-bar via PlotBrushes
                AddPlot(new Stroke(new SolidColorBrush(Colors.Green), 2f),
                        PlotStyle.Bar, "Delta");

                // Volume SMA line
                AddPlot(new Stroke(new SolidColorBrush(Colors.Yellow), 1f),
                        PlotStyle.Line, "Vol SMA");

                // Zero reference line — NT8 Line objects are immutable after SetDefaults;
                // remove it via the indicator's Plots tab if not wanted.
                AddLine(Brushes.Gray, 0, "Zero");
            }
            else if (State == State.DataLoaded)
            {
                // green ~80% opacity — matches Pine's color.new(color.green, 20)
                _bullBrush = new SolidColorBrush(Color.FromArgb(204, 0, 192, 0));
                _bullBrush.Freeze();

                // red ~80% opacity — matches Pine's color.new(color.red, 20)
                _bearBrush = new SolidColorBrush(Color.FromArgb(204, 220, 0, 0));
                _bearBrush.Freeze();
            }
        }

        protected override void OnBarUpdate()
        {
            // ── Delta calculation ─────────────────────────────────────
            double buyFrac = High[0] == Low[0] ? 0.5
                           : (Close[0] - Low[0]) / (High[0] - Low[0]);
            double bulls   = Volume[0] * buyFrac;
            double bears   = Volume[0] * (1.0 - buyFrac);
            double delta   = bulls - bears;

            Values[DELTA ][0] = delta;
            Values[VOLSMA][0] = SMA(Volume, VolAvgPeriod)[0];

            // Color each histogram bar green (bull) or red (bear)
            PlotBrushes[DELTA][0] = delta >= 0 ? _bullBrush : _bearBrush;

            // ── Info panel (top-right of subpanel, same tag = overwrites each bar) ──
            Draw.TextFixed(this, "vd_info",
                string.Format("Ask:   {0:N0}\nBid:   {1:N0}\nDelta: {2:N0}",
                    bulls, bears, delta),
                TextPosition.TopRight);
        }

        // ── Properties ────────────────────────────────────────────────

        [NinjaScriptProperty]
        [Range(1, int.MaxValue)]
        [Display(Name = "Volume MA Period", GroupName = "Volume Delta", Order = 1)]
        public int VolAvgPeriod { get; set; }
    }
}

#region NinjaScript generated code. Neither change nor remove.

namespace NinjaTrader.NinjaScript.Indicators
{
    public partial class Indicator : NinjaTrader.Gui.NinjaScript.IndicatorRenderBase
    {
        private aVolDelta[] cacheaVolDelta;

        public aVolDelta aVolDelta(int volAvgPeriod)
        {
            return aVolDelta(Input, volAvgPeriod);
        }

        public aVolDelta aVolDelta(ISeries<double> input, int volAvgPeriod)
        {
            if (cacheaVolDelta != null)
                for (int idx = 0; idx < cacheaVolDelta.Length; idx++)
                    if (cacheaVolDelta[idx] != null
                        && cacheaVolDelta[idx].VolAvgPeriod == volAvgPeriod
                        && cacheaVolDelta[idx].EqualsInput(input))
                        return cacheaVolDelta[idx];
            return CacheIndicator<aVolDelta>(
                new aVolDelta { VolAvgPeriod = volAvgPeriod },
                input, ref cacheaVolDelta);
        }
    }
}

namespace NinjaTrader.NinjaScript.MarketAnalyzerColumns
{
    public partial class MarketAnalyzerColumn : MarketAnalyzerColumnBase
    {
        public Indicators.aVolDelta aVolDelta(int volAvgPeriod)
        {
            return indicator.aVolDelta(Input, volAvgPeriod);
        }

        public Indicators.aVolDelta aVolDelta(ISeries<double> input, int volAvgPeriod)
        {
            return indicator.aVolDelta(input, volAvgPeriod);
        }
    }
}

namespace NinjaTrader.NinjaScript.Strategies
{
    public partial class Strategy : NinjaTrader.Gui.NinjaScript.StrategyRenderBase
    {
        public Indicators.aVolDelta aVolDelta(int volAvgPeriod)
        {
            return indicator.aVolDelta(Input, volAvgPeriod);
        }

        public Indicators.aVolDelta aVolDelta(ISeries<double> input, int volAvgPeriod)
        {
            return indicator.aVolDelta(input, volAvgPeriod);
        }
    }
}

#endregion
