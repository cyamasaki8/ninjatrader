// aSessionShade.cs — NinjaTrader 8
// Shades non-RTH (GLBX / overnight) bars with a semi-transparent overlay.
// RTH bars keep the chart's default background (black).
//
// Times use the chart's display timezone.
// Default assumes Pacific Time:  RTH = 6:30–13:00 PT  (9:30–16:00 ET)

#region Using declarations
using System;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Windows.Media;
using System.Xml.Serialization;
using NinjaTrader.Gui;
using NinjaTrader.Gui.Chart;
using NinjaTrader.NinjaScript;
using NinjaTrader.NinjaScript.Indicators;
using NinjaTrader.Data;
#endregion

namespace NinjaTrader.NinjaScript.Indicators
{
    public class aSessionShade : Indicator
    {
        private static readonly TimeSpan RTH_START = new TimeSpan(6, 30, 0);  // 9:30 ET
        private static readonly TimeSpan RTH_END   = new TimeSpan(13, 0, 0);  // 16:00 ET

        protected override void OnStateChange()
        {
            if (State == State.SetDefaults)
            {
                Name                     = "aSessionShade";
                Description              = "Shades GLBX (non-RTH) bars with a configurable overlay color.";
                Calculate                = Calculate.OnBarClose;
                IsOverlay                = true;
                IsSuspendedWhileInactive = true;
                DisplayInDataBox         = false;
                ScaleJustification       = ScaleJustification.Right;

                // Dark steel-blue, low opacity so price action stays clear
                GlbxBrush = new SolidColorBrush(Color.FromArgb(55, 30, 70, 130));
            }
        }

        protected override void OnBarUpdate()
        {
            TimeSpan t   = Time[0].TimeOfDay;
            bool     rth = t >= RTH_START && t < RTH_END;

            if (!rth)
                BackBrushes[0] = GlbxBrush;
        }

        // ── Properties ────────────────────────────────────────────────
        [NinjaScriptProperty]
        [XmlIgnore]
        [Display(Name = "GLBX Overlay Color",
                 Description = "Background color painted over non-RTH (GLBX/overnight) bars. Use low opacity on a black chart.",
                 GroupName = "Session Shade", Order = 1)]
        public Brush GlbxBrush { get; set; }

        [Browsable(false)]
        public string GlbxBrushSerializable
        {
            get => Serialize.BrushToString(GlbxBrush);
            set => GlbxBrush = Serialize.StringToBrush(value);
        }
    }
}

#region NinjaScript generated code. Neither change nor remove.

namespace NinjaTrader.NinjaScript.Indicators
{
public partial class Indicator : NinjaTrader.Gui.NinjaScript.IndicatorRenderBase
{
private aSessionShade[] cacheaSessionShade;
public aSessionShade aSessionShade()
{
return aSessionShade(Input);
}

public aSessionShade aSessionShade(ISeries<double> input)
{
if (cacheaSessionShade != null)
for (int idx = 0; idx < cacheaSessionShade.Length; idx++)
if (cacheaSessionShade[idx] != null && cacheaSessionShade[idx].EqualsInput(input))
return cacheaSessionShade[idx];
return CacheIndicator<aSessionShade>(new aSessionShade(), input, ref cacheaSessionShade);
}
}
}

namespace NinjaTrader.NinjaScript.MarketAnalyzerColumns
{
public partial class MarketAnalyzerColumn : MarketAnalyzerColumnBase
{
public Indicators.aSessionShade aSessionShade()
{
return indicator.aSessionShade(Input);
}

public Indicators.aSessionShade aSessionShade(ISeries<double> input)
{
return indicator.aSessionShade(input);
}
}
}

namespace NinjaTrader.NinjaScript.Strategies
{
public partial class Strategy : NinjaTrader.Gui.NinjaScript.StrategyRenderBase
{
public Indicators.aSessionShade aSessionShade()
{
return indicator.aSessionShade(Input);
}

public Indicators.aSessionShade aSessionShade(ISeries<double> input)
{
return indicator.aSessionShade(input);
}
}
}

#endregion
