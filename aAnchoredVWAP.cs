// aAnchoredVWAP.cs — NinjaTrader 8
// Port of TLADe Session AVWAP v2.0 (Pine Script)
//
// 4 session-anchored VWAPs anchored to ET boundary crossings:
//   Asia     18:00 ET  — Globex open / futures day start
//   Europe   03:00 ET  — London open
//   USA      09:30 ET  — US cash open
//   USA Prev promoted at 18:00 ET from the prior USA session; persists all day
//
// DST-safe: all times resolved via TimeZoneInfo "Eastern Standard Time".
// Gap detection: bar gaps > 6 h (weekends/holidays) treated as session crossings.

#region Using declarations
using System;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Windows.Media;
using System.Xml.Serialization;
using NinjaTrader.Gui;
using NinjaTrader.Gui.Chart;
using NinjaTrader.NinjaScript;
using NinjaTrader.NinjaScript.DrawingTools;
using NinjaTrader.NinjaScript.Indicators;
using NinjaTrader.Data;
#endregion

namespace NinjaTrader.NinjaScript.Indicators
{
    public class aAnchoredVWAP : Indicator
    {
        // ── ET timezone ───────────────────────────────────────────────
        private static readonly TimeZoneInfo TZ_ET = FindET();
        private static TimeZoneInfo FindET()
        {
            try   { return TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time"); }
            catch { return TimeZoneInfo.FindSystemTimeZoneById("America/New_York"); }
        }

        // ── AVWAP accumulators ────────────────────────────────────────
        private double _asiaPV,  _asiaVol;
        private double _euPV,    _euVol;
        private double _usaPV,   _usaVol;
        private double _prevPV,  _prevVol;

        // ── Plot indices ──────────────────────────────────────────────
        private const int ASIA = 0, EU = 1, USA = 2, PREV = 3;

        protected override void OnStateChange()
        {
            if (State == State.SetDefaults)
            {
                Name                     = "aAnchoredVWAP";
                Description              = "Session-anchored VWAPs: Asia, Europe, USA, USA Previous Day. Port of TLADe Session AVWAP v2.";
                Calculate                = Calculate.OnBarClose;
                IsOverlay                = true;
                IsSuspendedWhileInactive = true;
                ScaleJustification       = ScaleJustification.Right;

                // Session anchor times (ET)
                AsiaHour = 18; AsiaMinute = 0;
                EuHour   = 3;  EuMinute   = 0;
                UsaHour  = 9;  UsaMinute  = 30;

                // Visibility
                ShowAsia   = true;
                ShowEU     = true;
                ShowUSA    = true;
                ShowPrev   = true;
                ShowLabels = true;

                // Calculation
                PriceSource = "HLC3";

                // Plots — colors match the Pine defaults
                // Users can override colors in the indicator's Properties panel
                AddPlot(new Stroke(new SolidColorBrush(Color.FromRgb(255, 152,   0)), 2f),
                        PlotStyle.Line, "AVWAP Asia");
                AddPlot(new Stroke(new SolidColorBrush(Color.FromRgb( 38, 166, 154)), 2f),
                        PlotStyle.Line, "AVWAP Europe");
                AddPlot(new Stroke(new SolidColorBrush(Color.FromRgb( 41,  98, 255)), 2f),
                        PlotStyle.Line, "AVWAP USA");
                AddPlot(new Stroke(new SolidColorBrush(Color.FromArgb(128, 41,  98, 255)), 2f),
                        PlotStyle.Line, "AVWAP USA Prev");
            }
        }

        protected override void OnBarUpdate()
        {
            if (CurrentBar < 1) return;

            // ── Resolve ET times ──────────────────────────────────────
            DateTime et     = ToET(Time[0]);
            DateTime etPrev = ToET(Time[1]);

            int etMins     = et.Hour     * 60 + et.Minute;
            int etMinsPrev = etPrev.Hour * 60 + etPrev.Minute;

            int asiaTgt = AsiaHour * 60 + AsiaMinute;  // 1080 = 18:00 ET
            int euTgt   = EuHour   * 60 + EuMinute;    //  180 = 03:00 ET
            int usaTgt  = UsaHour  * 60 + UsaMinute;   //  570 = 09:30 ET

            // ── Gap detection (weekend / holiday) ─────────────────────
            bool isGap = (Time[0] - Time[1]).TotalHours > 6;

            // ── Session crossing flags ────────────────────────────────
            bool futuresReset = (etMins >= asiaTgt && etMinsPrev < asiaTgt)
                             || (isGap  && etMins >= asiaTgt);

            bool euReset      = (etMins >= euTgt   && etMinsPrev < euTgt)
                             || (isGap  && etMins >= euTgt  && etMins < usaTgt);

            bool usaReset     = (etMins >= usaTgt  && etMinsPrev < usaTgt)
                             || (isGap  && etMins >= usaTgt && etMins < asiaTgt);

            // ── 18:00 ET: promote USA → Prev, reset all sessions ─────
            if (futuresReset)
            {
                if (_usaVol > 0)
                {
                    _prevPV  = _usaPV;
                    _prevVol = _usaVol;
                }
                _asiaPV = _asiaVol = 0;
                _euPV   = _euVol   = 0;
                _usaPV  = _usaVol  = 0;
            }

            if (euReset)  { _euPV  = _euVol  = 0; }
            if (usaReset) { _usaPV = _usaVol = 0; }

            // ── Accumulate ────────────────────────────────────────────
            double src = GetSrc();
            double vol = Volume[0];
            double pv  = src * vol;

            // Asia: 18:00–03:00 ET (spans midnight — two conditions)
            if (etMins >= asiaTgt || etMins < euTgt)
            { _asiaPV += pv; _asiaVol += vol; }

            // Europe: 03:00–09:30 ET
            if (etMins >= euTgt && etMins < usaTgt)
            { _euPV += pv; _euVol += vol; }

            // USA: 09:30–18:00 ET
            if (etMins >= usaTgt && etMins < asiaTgt)
            { _usaPV += pv; _usaVol += vol; }

            // USA Prev: accumulates on ALL bars after promotion (anchored to prev USA open)
            if (_prevVol > 0)
            { _prevPV += pv; _prevVol += vol; }

            // ── Output ────────────────────────────────────────────────
            double asiaVal = _asiaVol > 0 ? _asiaPV / _asiaVol : double.NaN;
            double euVal   = _euVol   > 0 ? _euPV   / _euVol   : double.NaN;
            double usaVal  = _usaVol  > 0 ? _usaPV  / _usaVol  : double.NaN;
            double prevVal = _prevVol > 0 ? _prevPV / _prevVol : double.NaN;

            Values[ASIA][0] = ShowAsia ? asiaVal : double.NaN;
            Values[EU  ][0] = ShowEU   ? euVal   : double.NaN;
            Values[USA ][0] = ShowUSA  ? usaVal  : double.NaN;
            Values[PREV][0] = ShowPrev ? prevVal : double.NaN;

            // ── Labels (repositioned every bar → always at right edge) ─
            if (ShowLabels)
            {
                if (ShowAsia && !double.IsNaN(asiaVal))
                    Draw.Text(this, "lbl_asia", $"ASIA  {asiaVal:F2}", -3, asiaVal, Plots[ASIA].Brush);
                if (ShowEU && !double.IsNaN(euVal))
                    Draw.Text(this, "lbl_eu",   $"EU    {euVal:F2}",   -3, euVal,   Plots[EU  ].Brush);
                if (ShowUSA && !double.IsNaN(usaVal))
                    Draw.Text(this, "lbl_usa",  $"USA   {usaVal:F2}",  -3, usaVal,  Plots[USA ].Brush);
                if (ShowPrev && !double.IsNaN(prevVal))
                    Draw.Text(this, "lbl_prev", $"USA PD {prevVal:F2}", -3, prevVal, Plots[PREV].Brush);
            }
        }

        // ── Helpers ───────────────────────────────────────────────────
        private DateTime ToET(DateTime t)
        {
            try   { return TimeZoneInfo.ConvertTime(t, TZ_ET); }
            catch { return t; }
        }

        private double GetSrc()
        {
            switch (PriceSource)
            {
                case "OHLC4": return (Open[0] + High[0] + Low[0] + Close[0]) / 4.0;
                case "CLOSE": return Close[0];
                case "HL2":   return (High[0] + Low[0]) / 2.0;
                default:      return (High[0] + Low[0] + Close[0]) / 3.0; // HLC3
            }
        }

        // ── Properties ────────────────────────────────────────────────

        // Session times
        [NinjaScriptProperty] [Range(0, 23)]
        [Display(Name = "Asia Hour (ET)",   GroupName = "Session Times (ET)", Order = 1)]
        public int AsiaHour   { get; set; }

        [NinjaScriptProperty] [Range(0, 59)]
        [Display(Name = "Asia Minute",      GroupName = "Session Times (ET)", Order = 2)]
        public int AsiaMinute { get; set; }

        [NinjaScriptProperty] [Range(0, 23)]
        [Display(Name = "Europe Hour (ET)", GroupName = "Session Times (ET)", Order = 3)]
        public int EuHour     { get; set; }

        [NinjaScriptProperty] [Range(0, 59)]
        [Display(Name = "Europe Minute",    GroupName = "Session Times (ET)", Order = 4)]
        public int EuMinute   { get; set; }

        [NinjaScriptProperty] [Range(0, 23)]
        [Display(Name = "USA Hour (ET)",    GroupName = "Session Times (ET)", Order = 5)]
        public int UsaHour    { get; set; }

        [NinjaScriptProperty] [Range(0, 59)]
        [Display(Name = "USA Minute",       GroupName = "Session Times (ET)", Order = 6)]
        public int UsaMinute  { get; set; }

        // Visibility
        [NinjaScriptProperty]
        [Display(Name = "Show Asia",          GroupName = "Visibility", Order = 1)]
        public bool ShowAsia   { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Show Europe",        GroupName = "Visibility", Order = 2)]
        public bool ShowEU     { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Show USA",           GroupName = "Visibility", Order = 3)]
        public bool ShowUSA    { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Show USA Prev Day",  GroupName = "Visibility", Order = 4)]
        public bool ShowPrev   { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Show Labels",        GroupName = "Visibility", Order = 5)]
        public bool ShowLabels { get; set; }

        // Calculation
        [NinjaScriptProperty]
        [Display(Name = "Price Source (HLC3 / OHLC4 / CLOSE / HL2)",
                 GroupName = "Calculation", Order = 1)]
        public string PriceSource { get; set; }
    }
}

#region NinjaScript generated code. Neither change nor remove.

namespace NinjaTrader.NinjaScript.Indicators
{
public partial class Indicator : NinjaTrader.Gui.NinjaScript.IndicatorRenderBase
{
private aAnchoredVWAP[] cacheaAnchoredVWAP;
public aAnchoredVWAP aAnchoredVWAP()
{
return aAnchoredVWAP(Input);
}

public aAnchoredVWAP aAnchoredVWAP(ISeries<double> input)
{
if (cacheaAnchoredVWAP != null)
for (int idx = 0; idx < cacheaAnchoredVWAP.Length; idx++)
if (cacheaAnchoredVWAP[idx] != null && cacheaAnchoredVWAP[idx].EqualsInput(input))
return cacheaAnchoredVWAP[idx];
return CacheIndicator<aAnchoredVWAP>(new aAnchoredVWAP(), input, ref cacheaAnchoredVWAP);
}
}
}

namespace NinjaTrader.NinjaScript.MarketAnalyzerColumns
{
public partial class MarketAnalyzerColumn : MarketAnalyzerColumnBase
{
public Indicators.aAnchoredVWAP aAnchoredVWAP()
{
return indicator.aAnchoredVWAP(Input);
}

public Indicators.aAnchoredVWAP aAnchoredVWAP(ISeries<double> input)
{
return indicator.aAnchoredVWAP(input);
}
}
}

namespace NinjaTrader.NinjaScript.Strategies
{
public partial class Strategy : NinjaTrader.Gui.NinjaScript.StrategyRenderBase
{
public Indicators.aAnchoredVWAP aAnchoredVWAP()
{
return indicator.aAnchoredVWAP(Input);
}

public Indicators.aAnchoredVWAP aAnchoredVWAP(ISeries<double> input)
{
return indicator.aAnchoredVWAP(input);
}
}
}

#endregion
