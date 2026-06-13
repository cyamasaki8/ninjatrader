// aPDD.cs — NinjaTrader 8
// Draws the current session PDD (16:00 ET / 13:00 PT) as a solid line extending forward.
// Keeps the previous N sessions as dashed lines, each ending when the NEXT PDD is drawn.
//
// NOTE: Time comparisons use the chart's configured display timezone.
//       Default assumes Pacific Time (PT): PDD = 13:00 PT (16:00 ET).
//       If your chart displays Eastern Time, change PDD_TIME to 16:00.

#region Using declarations
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Windows.Media;
using NinjaTrader.Gui;
using NinjaTrader.Gui.Tools;
using NinjaTrader.NinjaScript.Indicators;
using NinjaTrader.NinjaScript.DrawingTools;
using NinjaTrader.Data;
#endregion

namespace NinjaTrader.NinjaScript.Indicators
{
    public class RTHCloseLineTagged : Indicator
    {
        // ── Anchor time (chart display timezone) ───────────────────────
        private static readonly TimeSpan PDD_TIME = new TimeSpan(13, 0, 0);  // 16:00 ET

        // ── Per-session record ─────────────────────────────────────────
        private class PDDRecord
        {
            public double Price;
            public int    DrawBar;   // CurrentBar when PDD line was created
            public int    CloseBar;  // CurrentBar when next PDD arrived (-1 = still active)
            public string LineTag;
            public string LabelTag;
        }

        private readonly List<PDDRecord> _records = new List<PDDRecord>();

        // ── Properties ────────────────────────────────────────────────
        [NinjaScriptProperty]
        [Range(1, 30)]
        [Display(
            Name = "Max Historical Sessions",
            Description = "Number of prior PDD sessions to display (each ending at following RTH open)",
            GroupName = "PDD Settings", Order = 1)]
        public int MaxSessions { get; set; }

        [NinjaScriptProperty]
        [System.Xml.Serialization.XmlIgnore]
        [Display(
            Name = "Line Color",
            GroupName = "PDD Settings", Order = 2)]
        public System.Windows.Media.Brush LineColor { get; set; }

        [System.ComponentModel.Browsable(false)]
        public string LineColorSerializable
        {
            get => Serialize.BrushToString(LineColor);
            set => LineColor = Serialize.StringToBrush(value);
        }

        // ── Lifecycle ─────────────────────────────────────────────────
        protected override void OnStateChange()
        {
            if (State == State.SetDefaults)
            {
                Name        = "SN_PinkDooDoo";
                Description = "PDD with 14-session history; each historical line ends at the following RTH open.";
                Calculate   = Calculate.OnBarClose;
                IsOverlay   = true;
                IsSuspendedWhileInactive = true;

                MaxSessions = 14;
                LineColor   = Brushes.Magenta;
            }
        }

        protected override void OnBarUpdate()
        {
            if (CurrentBar < 1) return;

            if (Time[0].TimeOfDay != PDD_TIME) return;

            // ── Close the previous active PDD exactly here ─────────────
            PDDRecord prev = FindActiveRecord();
            if (prev != null)
            {
                prev.CloseBar = CurrentBar;
                int startAgo  = CurrentBar - prev.DrawBar;
                // Redraw as dashed, ending at this bar (start of new PDD)
                Draw.Line(this, prev.LineTag, false,
                          startAgo, prev.Price,
                          0,        prev.Price,
                          LineColor, DashStyleHelper.Dash, 1, false);
            }

            // ── Draw the new PDD, extending forward ────────────────────
            string dateStr  = Time[0].Date.ToString("yyyyMMdd");
            string lineTag  = "PDD_line_"  + dateStr;
            string labelTag = "PDD_label_" + dateStr;

            var rec = new PDDRecord
            {
                Price    = Close[0],
                DrawBar  = CurrentBar,
                CloseBar = -1,
                LineTag  = lineTag,
                LabelTag = labelTag
            };
            _records.Add(rec);

            Draw.Line(this, lineTag, false,
                      0, rec.Price, -300, rec.Price,
                      LineColor, DashStyleHelper.Solid, 2, false);

            Draw.Text(this, labelTag,
                      $"PDD  {rec.Price:F2}", 0, rec.Price,
                      LineColor);

            TrimToMaxSessions();
        }

        // ── Helpers ───────────────────────────────────────────────────
        private PDDRecord FindActiveRecord()
        {
            for (int i = _records.Count - 1; i >= 0; i--)
                if (_records[i].CloseBar < 0)
                    return _records[i];
            return null;
        }

        private void TrimToMaxSessions()
        {
            // Count closed records; remove oldest closed ones beyond MaxSessions
            int closed = 0;
            for (int i = _records.Count - 1; i >= 0; i--)
                if (_records[i].CloseBar >= 0)
                    closed++;

            while (closed > MaxSessions)
            {
                // Remove oldest closed record from the front
                for (int i = 0; i < _records.Count; i++)
                {
                    if (_records[i].CloseBar >= 0)
                    {
                        RemoveDrawObject(_records[i].LineTag);
                        RemoveDrawObject(_records[i].LabelTag);
                        _records.RemoveAt(i);
                        closed--;
                        break;
                    }
                }
            }
        }
    }
}

#region NinjaScript generated code. Neither change nor remove.

namespace NinjaTrader.NinjaScript.Indicators
{
public partial class Indicator : NinjaTrader.Gui.NinjaScript.IndicatorRenderBase
{
private RTHCloseLineTagged[] cacheRTHCloseLineTagged;
public RTHCloseLineTagged RTHCloseLineTagged()
{
return RTHCloseLineTagged(Input);
}

public RTHCloseLineTagged RTHCloseLineTagged(ISeries<double> input)
{
if (cacheRTHCloseLineTagged != null)
for (int idx = 0; idx < cacheRTHCloseLineTagged.Length; idx++)
if (cacheRTHCloseLineTagged[idx] != null &&  cacheRTHCloseLineTagged[idx].EqualsInput(input))
return cacheRTHCloseLineTagged[idx];
return CacheIndicator<RTHCloseLineTagged>(new RTHCloseLineTagged(), input, ref cacheRTHCloseLineTagged);
}
}
}

namespace NinjaTrader.NinjaScript.MarketAnalyzerColumns
{
public partial class MarketAnalyzerColumn : MarketAnalyzerColumnBase
{
public Indicators.RTHCloseLineTagged RTHCloseLineTagged()
{
return indicator.RTHCloseLineTagged(Input);
}

public Indicators.RTHCloseLineTagged RTHCloseLineTagged(ISeries<double> input )
{
return indicator.RTHCloseLineTagged(input);
}
}
}

namespace NinjaTrader.NinjaScript.Strategies
{
public partial class Strategy : NinjaTrader.Gui.NinjaScript.StrategyRenderBase
{
public Indicators.RTHCloseLineTagged RTHCloseLineTagged()
{
return indicator.RTHCloseLineTagged(Input);
}

public Indicators.RTHCloseLineTagged RTHCloseLineTagged(ISeries<double> input )
{
return indicator.RTHCloseLineTagged(input);
}
}
}

#endregion
