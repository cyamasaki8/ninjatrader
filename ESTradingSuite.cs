// ESTradingSuite.cs — NinjaTrader 8 port of tv-visi-suite.pine
// ① DP Fib Levels  ② EMA Trend Color  ③ ORB + PDD
// ④ HTF Candle Overlay  ⑤ MTF Trend Dashboard  ⑥ SMC [LuxAlgo]
//
// INSTALL: Place in Documents\NinjaTrader 8\bin\Custom\Indicators\
//          Then: Tools > Edit NinjaScript > Indicator > right-click ESTradingSuite > Compile
//
// NOTE: All rendering is done via OnRender (SharpDX Direct2D).
//       ORB/PDD and SMC structure lines are stored as structs and drawn each frame.

#region Using declarations
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Windows.Media;
using System.Xml.Serialization;
using NinjaTrader.Cbi;
// Aliases — resolve ambiguities between SharpDX.Direct2D1 and System.Windows.Media / NinjaTrader
using DXDash    = SharpDX.Direct2D1.DashStyle;
using DXEllipse = SharpDX.Direct2D1.Ellipse;
using NinjaTrader.Gui;
using NinjaTrader.Gui.Chart;
using NinjaTrader.Data;
using NinjaTrader.NinjaScript;
using NinjaTrader.NinjaScript.DrawingTools;
using SharpDX;
using SharpDX.Direct2D1;
using SharpDX.DirectWrite;
#endregion

namespace NinjaTrader.NinjaScript.Indicators
{
    // ─────────────────────────────────────────────────────────────────
    //  HELPER TYPES
    // ─────────────────────────────────────────────────────────────────
    internal struct DPLevel
    {
        public double Price;
        public System.Windows.Media.Color Color;
        public string Label;
        public bool   Dashed;
        public int    XFromBars; // bars right of last bar where line starts
        public int    XToBars;   // bars right of last bar where line ends
    }

    internal class OBEntry
    {
        public double Hi, Lo;
        public int    BarIdx;
        public int    Bias; // 1=bull, -1=bear
    }

    internal class FVGEntry
    {
        public double Top, Bot;
        public int    Bias;
        public int    LeftBar, RightBar;
    }

    internal class StructEvt
    {
        public int    FromBar, ToBar;
        public double Price;
        public bool   IsBOS;
        public bool   Bull;
        public bool   Internal;
    }

    internal class EqHLEvt
    {
        public int    FromBar, ToBar;
        public double Price;
        public bool   IsHigh;
    }

    internal class SwingLabel
    {
        public int    BarIdx;
        public double Price;
        public string Tag;
        public bool   IsHigh;
    }

    internal class SMCPivot
    {
        public double Current = double.NaN;
        public double Last    = double.NaN;
        public bool   Crossed = false;
        public int    BarIdx  = -1;
    }

    // ─────────────────────────────────────────────────────────────────
    //  MAIN INDICATOR
    // ─────────────────────────────────────────────────────────────────
    public class ESTradingSuite : Indicator
    {
        // ── SMC bias constants ──
        private const int BULLISH = 1;
        private const int BEARISH = -1;

        // ── Fib ratios (matching Pine Script) ──
        private const double SUP_C = 0.236;
        private const double R1_C  = 0.382, R2_C = 0.500, R3_C = 0.618, R4_C = 0.750;
        private const double SWP_C = 0.127;
        private const double TP1_C = 0.272, TP2_C = 0.382, TP3_C = 0.618, TP4_C = 0.786;
        private const double TP5_C = 1.000, TP6_C = 1.272, TP7_C = 1.414, TP8_C = 1.618;

        // ── BarsArray index map ──
        // [0]  Primary (chart TF)
        // [1]  HTF1 (default 60 min)
        // [2]  HTF2 (default Weekly)
        // [3]  1 min  — MTF
        // [4]  3 min
        // [5]  5 min
        // [6]  15 min
        // [7]  60 min
        // [8]  240 min
        // [9]  Daily
        // [10] Weekly
        private const int IDX_HTF1  = 1;
        private const int IDX_HTF2  = 2;
        private const int IDX_MTF0  = 3; // 1m … [3..10]

        // ── Eastern Time zone (Windows / Linux-compatible) ──
        private static readonly TimeZoneInfo TZ_ET = FindET();
        private static TimeZoneInfo FindET()
        {
            try   { return TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time"); }
            catch { return TimeZoneInfo.FindSystemTimeZoneById("America/New_York"); }
        }

        // ─────────────────────────────────────────────────────────────
        //  FIELDS — Module 1: DP Fib
        // ─────────────────────────────────────────────────────────────
        private double dynDP0 = double.NaN, dynDP1 = double.NaN;
        private double ovHi   = double.NaN, ovLo   = double.NaN;
        private double sDP0   = double.NaN, sDP1   = double.NaN;
        private List<DPLevel> dpLevels = new List<DPLevel>();

        // ─────────────────────────────────────────────────────────────
        //  FIELDS — Module 2: EMA
        // ─────────────────────────────────────────────────────────────
        private Series<double> emaValSeries;  // manually computed EMA (avoids child-indicator timing issues)
        private Series<double> emaBullSeries; // 1=bull, 0=bear per bar
        private double         emaK;          // EMA smoothing factor

        // ─────────────────────────────────────────────────────────────
        //  FIELDS — Module 3: ORB + PDD
        // ─────────────────────────────────────────────────────────────
        private double orbHi = double.NaN, orbLo = double.NaN;
        private int    orbStartBar = -1, orbEndBar = -1;
        private double pddPrice = double.NaN;
        private int    pddBar   = -1;

        // ─────────────────────────────────────────────────────────────
        //  FIELDS — Module 4: HTF Candle Overlay
        // ─────────────────────────────────────────────────────────────
        private const int MAX_HTF1 = 15;
        private const int MAX_HTF2 = 5;
        private double[] h1O = new double[MAX_HTF1], h1H = new double[MAX_HTF1];
        private double[] h1L = new double[MAX_HTF1], h1C = new double[MAX_HTF1];
        private int      h1Count = 0;
        private double[] h2O = new double[MAX_HTF2], h2H = new double[MAX_HTF2];
        private double[] h2L = new double[MAX_HTF2], h2C = new double[MAX_HTF2];
        private int      h2Count = 0;

        // ─────────────────────────────────────────────────────────────
        //  FIELDS — Module 5: MTF Dashboard
        // ─────────────────────────────────────────────────────────────
        private EMA[] mtfFast = new EMA[8];
        private EMA[] mtfSlow = new EMA[8];
        private bool[] mtfBull = new bool[8];

        // ─────────────────────────────────────────────────────────────
        //  FIELDS — Module 6: SMC
        // ─────────────────────────────────────────────────────────────
        private SMCPivot swHigh  = new SMCPivot(), swLow   = new SMCPivot();
        private SMCPivot intHigh = new SMCPivot(), intLow  = new SMCPivot();
        private SMCPivot eqHigh  = new SMCPivot(), eqLow   = new SMCPivot();
        private int swBias  = 0;
        private int intBias = 0;

        // trailing strong/weak high-low
        private double trailTop = double.NaN, trailBot = double.NaN;
        private int    trailTopBar = -1,      trailBotBar = -1;

        // leg state (persists across bars like Pine `var leg`)
        private int prevSwLeg  = -1;
        private int prevIntLeg = -1;
        private int prevEqLeg  = -1;

        private ATR atr200;

        // parsed high/low arrays (for OB order-block detection)
        private List<double> parsedH = new List<double>();
        private List<double> parsedL = new List<double>();

        // visual element lists (rendered each frame in OnRender)
        private List<OBEntry>     swOBs    = new List<OBEntry>();
        private List<OBEntry>     intOBs   = new List<OBEntry>();
        private List<FVGEntry>    fvgList  = new List<FVGEntry>();
        private List<StructEvt>   structList = new List<StructEvt>();
        private List<EqHLEvt>     eqHLList   = new List<EqHLEvt>();
        private List<SwingLabel>  swPtList   = new List<SwingLabel>();

        // SMC HTF levels
        private double smcDH = double.NaN, smcDL = double.NaN;
        private int    smcDHBar = -1,      smcDLBar = -1;
        private double smcWH = double.NaN, smcWL = double.NaN;
        private int    smcWHBar = -1,      smcWLBar = -1;
        private double smcMH = double.NaN, smcML = double.NaN;
        private int    smcMHBar = -1,      smcMLBar = -1;

        // SMC candle color for current bar
        private bool smcCandleBull = false, smcCandleBear = false;

        // ─────────────────────────────────────────────────────────────
        //  PROPERTIES — Module Toggles
        // ─────────────────────────────────────────────────────────────
        [NinjaScriptProperty]
        [Display(Name = "① DP Fib Levels",       GroupName = "Modules", Order = 1)]
        public bool ModDP { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "② EMA Trend Color",     GroupName = "Modules", Order = 2)]
        public bool ModEMA { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "③ ORB + PDD",           GroupName = "Modules", Order = 3)]
        public bool ModORB { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "④ HTF Candle Overlay",  GroupName = "Modules", Order = 4)]
        public bool ModHTF { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "⑤ MTF Trend Dashboard", GroupName = "Modules", Order = 5)]
        public bool ModMTF { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "⑥ SMC [LuxAlgo]",       GroupName = "Modules", Order = 6)]
        public bool ModSMC { get; set; }

        // ─────────────────────────────────────────────────────────────
        //  PROPERTIES — Module 1: DP
        // ─────────────────────────────────────────────────────────────
        [NinjaScriptProperty]
        [Display(Name = "Anchor Mode (Dynamic/Session/Both)", GroupName = "DP — Anchor", Order = 1)]
        public string DPMode { get; set; }

        [NinjaScriptProperty]
        [Range(3, 50)]
        [Display(Name = "Dynamic Pivot Length", GroupName = "DP — Anchor", Order = 2)]
        public int PivLen { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Session: Lock at 9:45 ORB", GroupName = "DP — Anchor", Order = 3)]
        public bool UseORBdp { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Session: Midnight Snapshot", GroupName = "DP — Anchor", Order = 4)]
        public bool UseMid { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Show Retracements (SUPPORT, R1–R4)", GroupName = "DP — Display", Order = 1)]
        public bool ShowR { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Show Extensions (SWEEP, TP1–TP8)", GroupName = "DP — Display", Order = 2)]
        public bool ShowTP { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Show DAY (Session) Levels", GroupName = "DP — Display", Order = 3)]
        public bool ShowDay { get; set; }

        [NinjaScriptProperty]
        [Range(50, 1000)]
        [Display(Name = "Extend Lines (bars right)", GroupName = "DP — Display", Order = 4)]
        public int ExtBars { get; set; }

        [NinjaScriptProperty]
        [Range(1, 20)]
        [Display(Name = "Label Offset (bars)", GroupName = "DP — Display", Order = 5)]
        public int LblOff { get; set; }

        [NinjaScriptProperty]
        [XmlIgnore]
        [Display(Name = "DP-0 / DP-1 Color", GroupName = "DP — Colors", Order = 1)]
        public System.Windows.Media.Brush DpBrush { get; set; }
        [Browsable(false)]
        public string DpBrushSerializable
        { get => Serialize.BrushToString(DpBrush); set => DpBrush = Serialize.StringToBrush(value); }

        [NinjaScriptProperty]
        [XmlIgnore]
        [Display(Name = "Bullish TP Color", GroupName = "DP — Colors", Order = 2)]
        public System.Windows.Media.Brush BullTpBrush { get; set; }
        [Browsable(false)]
        public string BullTpBrushSerializable
        { get => Serialize.BrushToString(BullTpBrush); set => BullTpBrush = Serialize.StringToBrush(value); }

        [NinjaScriptProperty]
        [XmlIgnore]
        [Display(Name = "Bearish TP Color", GroupName = "DP — Colors", Order = 3)]
        public System.Windows.Media.Brush BearTpBrush { get; set; }
        [Browsable(false)]
        public string BearTpBrushSerializable
        { get => Serialize.BrushToString(BearTpBrush); set => BearTpBrush = Serialize.StringToBrush(value); }

        [NinjaScriptProperty]
        [XmlIgnore]
        [Display(Name = "SWEEP Color", GroupName = "DP — Colors", Order = 4)]
        public System.Windows.Media.Brush SwpBrush { get; set; }
        [Browsable(false)]
        public string SwpBrushSerializable
        { get => Serialize.BrushToString(SwpBrush); set => SwpBrush = Serialize.StringToBrush(value); }

        [NinjaScriptProperty]
        [XmlIgnore]
        [Display(Name = "R1–R4 Color", GroupName = "DP — Colors", Order = 5)]
        public System.Windows.Media.Brush RetraceBrush { get; set; }
        [Browsable(false)]
        public string RetraceBrushSerializable
        { get => Serialize.BrushToString(RetraceBrush); set => RetraceBrush = Serialize.StringToBrush(value); }

        [NinjaScriptProperty]
        [XmlIgnore]
        [Display(Name = "SUPPORT Color", GroupName = "DP — Colors", Order = 6)]
        public System.Windows.Media.Brush SupBrush { get; set; }
        [Browsable(false)]
        public string SupBrushSerializable
        { get => Serialize.BrushToString(SupBrush); set => SupBrush = Serialize.StringToBrush(value); }

        [NinjaScriptProperty]
        [XmlIgnore]
        [Display(Name = "DAY Levels Color", GroupName = "DP — Colors", Order = 7)]
        public System.Windows.Media.Brush DayBrush { get; set; }
        [Browsable(false)]
        public string DayBrushSerializable
        { get => Serialize.BrushToString(DayBrush); set => DayBrush = Serialize.StringToBrush(value); }

        // ─────────────────────────────────────────────────────────────
        //  PROPERTIES — Module 2: EMA
        // ─────────────────────────────────────────────────────────────
        [NinjaScriptProperty]
        [Range(1, 500)]
        [Display(Name = "Length", GroupName = "EMA", Order = 1)]
        public int EmaLen { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Source (Close/OHLC4/HLC3/HLCC4)", GroupName = "EMA", Order = 2)]
        public string EmaSrc { get; set; }

        [NinjaScriptProperty]
        [Range(1, 4)]
        [Display(Name = "Line Width", GroupName = "EMA", Order = 3)]
        public int EmaWidth { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Color Candles", GroupName = "EMA", Order = 4)]
        public bool ColorCndl { get; set; }

        [NinjaScriptProperty]
        [XmlIgnore]
        [Display(Name = "Above EMA Color", GroupName = "EMA", Order = 5)]
        public System.Windows.Media.Brush EmaBullBrush { get; set; }
        [Browsable(false)]
        public string EmaBullBrushSerializable
        { get => Serialize.BrushToString(EmaBullBrush); set => EmaBullBrush = Serialize.StringToBrush(value); }

        [NinjaScriptProperty]
        [XmlIgnore]
        [Display(Name = "Below EMA Color", GroupName = "EMA", Order = 6)]
        public System.Windows.Media.Brush EmaBearBrush { get; set; }
        [Browsable(false)]
        public string EmaBearBrushSerializable
        { get => Serialize.BrushToString(EmaBearBrush); set => EmaBearBrush = Serialize.StringToBrush(value); }

        // ─────────────────────────────────────────────────────────────
        //  PROPERTIES — Module 3: ORB + PDD
        // ─────────────────────────────────────────────────────────────
        [NinjaScriptProperty]
        [XmlIgnore]
        [Display(Name = "ORB Color", GroupName = "ORB", Order = 1)]
        public System.Windows.Media.Brush OrbBrush { get; set; }
        [Browsable(false)]
        public string OrbBrushSerializable
        { get => Serialize.BrushToString(OrbBrush); set => OrbBrush = Serialize.StringToBrush(value); }

        [NinjaScriptProperty]
        [Range(1, 4)]
        [Display(Name = "ORB Line Width", GroupName = "ORB", Order = 2)]
        public int OrbLineW { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "ORB Labels", GroupName = "ORB", Order = 3)]
        public bool ShowORBLabels { get; set; }

        [NinjaScriptProperty]
        [XmlIgnore]
        [Display(Name = "PDD Color", GroupName = "PDD", Order = 1)]
        public System.Windows.Media.Brush PddBrush { get; set; }
        [Browsable(false)]
        public string PddBrushSerializable
        { get => Serialize.BrushToString(PddBrush); set => PddBrush = Serialize.StringToBrush(value); }

        [NinjaScriptProperty]
        [Range(1, 4)]
        [Display(Name = "PDD Line Width", GroupName = "PDD", Order = 2)]
        public int PddLineW { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "PDD Label", GroupName = "PDD", Order = 3)]
        public bool ShowPDDLabel { get; set; }

        // ─────────────────────────────────────────────────────────────
        //  PROPERTIES — Module 4: HTF Candle Overlay
        // ─────────────────────────────────────────────────────────────
        [NinjaScriptProperty]
        [Display(Name = "HTF1 Timeframe (e.g. 60, 240, D, W)", GroupName = "HTF Overlay 1", Order = 1)]
        public string Htf1TF { get; set; }

        [NinjaScriptProperty]
        [Range(1, 15)]
        [Display(Name = "HTF1 Candle Count", GroupName = "HTF Overlay 1", Order = 2)]
        public int Htf1Count { get; set; }

        [NinjaScriptProperty]
        [Range(2, 20)]
        [Display(Name = "HTF1 Width (bars)", GroupName = "HTF Overlay 1", Order = 3)]
        public int Htf1Width { get; set; }

        [NinjaScriptProperty]
        [Range(0, 10)]
        [Display(Name = "HTF1 Gap", GroupName = "HTF Overlay 1", Order = 4)]
        public int Htf1Gap { get; set; }

        [NinjaScriptProperty]
        [Range(0, 50)]
        [Display(Name = "HTF1 Right Gap", GroupName = "HTF Overlay 1", Order = 5)]
        public int Htf1Right { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "HTF1 Labels", GroupName = "HTF Overlay 1", Order = 6)]
        public bool Htf1Labels { get; set; }

        [NinjaScriptProperty]
        [XmlIgnore]
        [Display(Name = "HTF1 Bull Body", GroupName = "HTF Overlay 1", Order = 7)]
        public System.Windows.Media.Brush Htf1BullBrush { get; set; }
        [Browsable(false)]
        public string Htf1BullBrushSerializable
        { get => Serialize.BrushToString(Htf1BullBrush); set => Htf1BullBrush = Serialize.StringToBrush(value); }

        [NinjaScriptProperty]
        [XmlIgnore]
        [Display(Name = "HTF1 Bear Body", GroupName = "HTF Overlay 1", Order = 8)]
        public System.Windows.Media.Brush Htf1BearBrush { get; set; }
        [Browsable(false)]
        public string Htf1BearBrushSerializable
        { get => Serialize.BrushToString(Htf1BearBrush); set => Htf1BearBrush = Serialize.StringToBrush(value); }

        [NinjaScriptProperty]
        [XmlIgnore]
        [Display(Name = "HTF1 Wick", GroupName = "HTF Overlay 1", Order = 9)]
        public System.Windows.Media.Brush Htf1WickBrush { get; set; }
        [Browsable(false)]
        public string Htf1WickBrushSerializable
        { get => Serialize.BrushToString(Htf1WickBrush); set => Htf1WickBrush = Serialize.StringToBrush(value); }

        [NinjaScriptProperty]
        [Display(Name = "Show HTF2", GroupName = "HTF Overlay 2", Order = 1)]
        public bool ShowHTF2 { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "HTF2 Timeframe (e.g. 60, 240, D, W)", GroupName = "HTF Overlay 2", Order = 2)]
        public string Htf2TF { get; set; }

        [NinjaScriptProperty]
        [Range(1, 5)]
        [Display(Name = "HTF2 Candle Count", GroupName = "HTF Overlay 2", Order = 3)]
        public int Htf2Count { get; set; }

        [NinjaScriptProperty]
        [Range(2, 30)]
        [Display(Name = "HTF2 Width (bars)", GroupName = "HTF Overlay 2", Order = 4)]
        public int Htf2Width { get; set; }

        [NinjaScriptProperty]
        [Range(0, 10)]
        [Display(Name = "HTF2 Gap", GroupName = "HTF Overlay 2", Order = 5)]
        public int Htf2Gap { get; set; }

        [NinjaScriptProperty]
        [Range(0, 200)]
        [Display(Name = "HTF2 Right Gap", GroupName = "HTF Overlay 2", Order = 6)]
        public int Htf2Right { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "HTF2 Labels", GroupName = "HTF Overlay 2", Order = 7)]
        public bool Htf2Labels { get; set; }

        [NinjaScriptProperty]
        [XmlIgnore]
        [Display(Name = "HTF2 Bull Body", GroupName = "HTF Overlay 2", Order = 8)]
        public System.Windows.Media.Brush Htf2BullBrush { get; set; }
        [Browsable(false)]
        public string Htf2BullBrushSerializable
        { get => Serialize.BrushToString(Htf2BullBrush); set => Htf2BullBrush = Serialize.StringToBrush(value); }

        [NinjaScriptProperty]
        [XmlIgnore]
        [Display(Name = "HTF2 Bear Body", GroupName = "HTF Overlay 2", Order = 9)]
        public System.Windows.Media.Brush Htf2BearBrush { get; set; }
        [Browsable(false)]
        public string Htf2BearBrushSerializable
        { get => Serialize.BrushToString(Htf2BearBrush); set => Htf2BearBrush = Serialize.StringToBrush(value); }

        [NinjaScriptProperty]
        [XmlIgnore]
        [Display(Name = "HTF2 Wick", GroupName = "HTF Overlay 2", Order = 10)]
        public System.Windows.Media.Brush Htf2WickBrush { get; set; }
        [Browsable(false)]
        public string Htf2WickBrushSerializable
        { get => Serialize.BrushToString(Htf2WickBrush); set => Htf2WickBrush = Serialize.StringToBrush(value); }

        // ─────────────────────────────────────────────────────────────
        //  PROPERTIES — Module 5: MTF Dashboard
        // ─────────────────────────────────────────────────────────────
        [NinjaScriptProperty]
        [Range(1, 100)]
        [Display(Name = "Fast EMA", GroupName = "MTF Dashboard", Order = 1)]
        public int MtfFastLen { get; set; }

        [NinjaScriptProperty]
        [Range(1, 200)]
        [Display(Name = "Slow EMA", GroupName = "MTF Dashboard", Order = 2)]
        public int MtfSlowLen { get; set; }

        [NinjaScriptProperty] [Display(Name = "Show 1m",  GroupName = "MTF Dashboard", Order = 3)]
        public bool MtfShow1m  { get; set; }
        [NinjaScriptProperty] [Display(Name = "Show 3m",  GroupName = "MTF Dashboard", Order = 4)]
        public bool MtfShow3m  { get; set; }
        [NinjaScriptProperty] [Display(Name = "Show 5m",  GroupName = "MTF Dashboard", Order = 5)]
        public bool MtfShow5m  { get; set; }
        [NinjaScriptProperty] [Display(Name = "Show 15m", GroupName = "MTF Dashboard", Order = 6)]
        public bool MtfShow15m { get; set; }
        [NinjaScriptProperty] [Display(Name = "Show 1h",  GroupName = "MTF Dashboard", Order = 7)]
        public bool MtfShow1h  { get; set; }
        [NinjaScriptProperty] [Display(Name = "Show 4h",  GroupName = "MTF Dashboard", Order = 8)]
        public bool MtfShow4h  { get; set; }
        [NinjaScriptProperty] [Display(Name = "Show D",   GroupName = "MTF Dashboard", Order = 9)]
        public bool MtfShowD   { get; set; }
        [NinjaScriptProperty] [Display(Name = "Show W",   GroupName = "MTF Dashboard", Order = 10)]
        public bool MtfShowW   { get; set; }

        [NinjaScriptProperty]
        [XmlIgnore]
        [Display(Name = "Bull Color", GroupName = "MTF Dashboard", Order = 11)]
        public System.Windows.Media.Brush MtfBullBrush { get; set; }
        [Browsable(false)]
        public string MtfBullBrushSerializable
        { get => Serialize.BrushToString(MtfBullBrush); set => MtfBullBrush = Serialize.StringToBrush(value); }

        [NinjaScriptProperty]
        [XmlIgnore]
        [Display(Name = "Bear Color", GroupName = "MTF Dashboard", Order = 12)]
        public System.Windows.Media.Brush MtfBearBrush { get; set; }
        [Browsable(false)]
        public string MtfBearBrushSerializable
        { get => Serialize.BrushToString(MtfBearBrush); set => MtfBearBrush = Serialize.StringToBrush(value); }

        // ─────────────────────────────────────────────────────────────
        //  PROPERTIES — Module 6: SMC
        // ─────────────────────────────────────────────────────────────
        [NinjaScriptProperty]
        [Display(Name = "Mode (Historical/Present)", GroupName = "SMC", Order = 1)]
        public string SmcMode { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Style (Colored/Monochrome)", GroupName = "SMC", Order = 2)]
        public string SmcStyleStr { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Color Candles (SMC)", GroupName = "SMC", Order = 3)]
        public bool SmcColorCandles { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Show Internal Structure", GroupName = "SMC — Internal", Order = 1)]
        public bool ShowInternals { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Bull Filter (All/BOS/CHoCH)", GroupName = "SMC — Internal", Order = 2)]
        public string IntBullFilter { get; set; }

        [NinjaScriptProperty]
        [XmlIgnore]
        [Display(Name = "Bull Color", GroupName = "SMC — Internal", Order = 3)]
        public System.Windows.Media.Brush IntBullBrush { get; set; }
        [Browsable(false)]
        public string IntBullBrushSerializable
        { get => Serialize.BrushToString(IntBullBrush); set => IntBullBrush = Serialize.StringToBrush(value); }

        [NinjaScriptProperty]
        [Display(Name = "Bear Filter (All/BOS/CHoCH)", GroupName = "SMC — Internal", Order = 4)]
        public string IntBearFilter { get; set; }

        [NinjaScriptProperty]
        [XmlIgnore]
        [Display(Name = "Bear Color", GroupName = "SMC — Internal", Order = 5)]
        public System.Windows.Media.Brush IntBearBrush { get; set; }
        [Browsable(false)]
        public string IntBearBrushSerializable
        { get => Serialize.BrushToString(IntBearBrush); set => IntBearBrush = Serialize.StringToBrush(value); }

        [NinjaScriptProperty]
        [Display(Name = "Confluence Filter", GroupName = "SMC — Internal", Order = 6)]
        public bool IntConfluenceFilter { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Show Swing Structure", GroupName = "SMC — Swing", Order = 1)]
        public bool ShowSwingStruct { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Bull Filter (All/BOS/CHoCH)", GroupName = "SMC — Swing", Order = 2)]
        public string SwBullFilter { get; set; }

        [NinjaScriptProperty]
        [XmlIgnore]
        [Display(Name = "Bull Color", GroupName = "SMC — Swing", Order = 3)]
        public System.Windows.Media.Brush SwBullBrush { get; set; }
        [Browsable(false)]
        public string SwBullBrushSerializable
        { get => Serialize.BrushToString(SwBullBrush); set => SwBullBrush = Serialize.StringToBrush(value); }

        [NinjaScriptProperty]
        [Display(Name = "Bear Filter (All/BOS/CHoCH)", GroupName = "SMC — Swing", Order = 4)]
        public string SwBearFilter { get; set; }

        [NinjaScriptProperty]
        [XmlIgnore]
        [Display(Name = "Bear Color", GroupName = "SMC — Swing", Order = 5)]
        public System.Windows.Media.Brush SwBearBrush { get; set; }
        [Browsable(false)]
        public string SwBearBrushSerializable
        { get => Serialize.BrushToString(SwBearBrush); set => SwBearBrush = Serialize.StringToBrush(value); }

        [NinjaScriptProperty]
        [Display(Name = "Show Swing Points (HH/HL/LH/LL)", GroupName = "SMC — Swing", Order = 6)]
        public bool ShowSwingPts { get; set; }

        [NinjaScriptProperty]
        [Range(10, 200)]
        [Display(Name = "Swing Length", GroupName = "SMC — Swing", Order = 7)]
        public int SwingLength { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Show Strong/Weak High/Low", GroupName = "SMC — Swing", Order = 8)]
        public bool ShowHighLowSwings { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Show Internal Order Blocks", GroupName = "SMC — OB", Order = 1)]
        public bool ShowIntOB { get; set; }

        [NinjaScriptProperty]
        [Range(1, 20)]
        [Display(Name = "Max Internal OBs", GroupName = "SMC — OB", Order = 2)]
        public int IntOBSize { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Show Swing Order Blocks", GroupName = "SMC — OB", Order = 3)]
        public bool ShowSwOB { get; set; }

        [NinjaScriptProperty]
        [Range(1, 20)]
        [Display(Name = "Max Swing OBs", GroupName = "SMC — OB", Order = 4)]
        public int SwOBSize { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "OB Filter (Atr/Range)", GroupName = "SMC — OB", Order = 5)]
        public string OBFilter { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "OB Mitigation (Close/HighLow)", GroupName = "SMC — OB", Order = 6)]
        public string OBMitigation { get; set; }

        [NinjaScriptProperty]
        [XmlIgnore]
        [Display(Name = "Internal Bull OB", GroupName = "SMC — OB", Order = 7)]
        public System.Windows.Media.Brush IntBullOBBrush { get; set; }
        [Browsable(false)]
        public string IntBullOBBrushSerializable
        { get => Serialize.BrushToString(IntBullOBBrush); set => IntBullOBBrush = Serialize.StringToBrush(value); }

        [NinjaScriptProperty]
        [XmlIgnore]
        [Display(Name = "Internal Bear OB", GroupName = "SMC — OB", Order = 8)]
        public System.Windows.Media.Brush IntBearOBBrush { get; set; }
        [Browsable(false)]
        public string IntBearOBBrushSerializable
        { get => Serialize.BrushToString(IntBearOBBrush); set => IntBearOBBrush = Serialize.StringToBrush(value); }

        [NinjaScriptProperty]
        [XmlIgnore]
        [Display(Name = "Swing Bull OB", GroupName = "SMC — OB", Order = 9)]
        public System.Windows.Media.Brush SwBullOBBrush { get; set; }
        [Browsable(false)]
        public string SwBullOBBrushSerializable
        { get => Serialize.BrushToString(SwBullOBBrush); set => SwBullOBBrush = Serialize.StringToBrush(value); }

        [NinjaScriptProperty]
        [XmlIgnore]
        [Display(Name = "Swing Bear OB", GroupName = "SMC — OB", Order = 10)]
        public System.Windows.Media.Brush SwBearOBBrush { get; set; }
        [Browsable(false)]
        public string SwBearOBBrushSerializable
        { get => Serialize.BrushToString(SwBearOBBrush); set => SwBearOBBrush = Serialize.StringToBrush(value); }

        [NinjaScriptProperty]
        [Display(Name = "Show Equal Highs/Lows", GroupName = "SMC — EQH/EQL", Order = 1)]
        public bool ShowEqHL { get; set; }

        [NinjaScriptProperty]
        [Range(1, 20)]
        [Display(Name = "Bars Confirmation", GroupName = "SMC — EQH/EQL", Order = 2)]
        public int EqHLLength { get; set; }

        [NinjaScriptProperty]
        [Range(0.0, 0.5)]
        [Display(Name = "Threshold (× ATR)", GroupName = "SMC — EQH/EQL", Order = 3)]
        public double EqHLThreshold { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Show Fair Value Gaps", GroupName = "SMC — FVG", Order = 1)]
        public bool ShowFVG { get; set; }

        [NinjaScriptProperty]
        [XmlIgnore]
        [Display(Name = "Bull FVG Color", GroupName = "SMC — FVG", Order = 2)]
        public System.Windows.Media.Brush FVGBullBrush { get; set; }
        [Browsable(false)]
        public string FVGBullBrushSerializable
        { get => Serialize.BrushToString(FVGBullBrush); set => FVGBullBrush = Serialize.StringToBrush(value); }

        [NinjaScriptProperty]
        [XmlIgnore]
        [Display(Name = "Bear FVG Color", GroupName = "SMC — FVG", Order = 3)]
        public System.Windows.Media.Brush FVGBearBrush { get; set; }
        [Browsable(false)]
        public string FVGBearBrushSerializable
        { get => Serialize.BrushToString(FVGBearBrush); set => FVGBearBrush = Serialize.StringToBrush(value); }

        [NinjaScriptProperty]
        [Display(Name = "Show Daily Levels", GroupName = "SMC — Zones", Order = 1)]
        public bool ShowDailyLvl { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Show Weekly Levels", GroupName = "SMC — Zones", Order = 2)]
        public bool ShowWeeklyLvl { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Show Monthly Levels", GroupName = "SMC — Zones", Order = 3)]
        public bool ShowMonthlyLvl { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Show Premium/Discount Zones", GroupName = "SMC — Zones", Order = 4)]
        public bool ShowPDZ { get; set; }

        [NinjaScriptProperty]
        [XmlIgnore]
        [Display(Name = "Premium Color", GroupName = "SMC — Zones", Order = 5)]
        public System.Windows.Media.Brush PremiumBrush { get; set; }
        [Browsable(false)]
        public string PremiumBrushSerializable
        { get => Serialize.BrushToString(PremiumBrush); set => PremiumBrush = Serialize.StringToBrush(value); }

        [NinjaScriptProperty]
        [XmlIgnore]
        [Display(Name = "Discount Color", GroupName = "SMC — Zones", Order = 6)]
        public System.Windows.Media.Brush DiscountBrush { get; set; }
        [Browsable(false)]
        public string DiscountBrushSerializable
        { get => Serialize.BrushToString(DiscountBrush); set => DiscountBrush = Serialize.StringToBrush(value); }

        // ─────────────────────────────────────────────────────────────
        //  OnStateChange
        // ─────────────────────────────────────────────────────────────
        protected override void OnStateChange()
        {
            if (State == State.SetDefaults)
            {
                Name        = "ES Trading Suite [CE]";
                Description = "ES Trading Suite — DP Fib, EMA, ORB+PDD, HTF Candle, MTF Dashboard, SMC";
                IsOverlay   = true;
                IsSuspendedWhileInactive = false;
                Calculate   = Calculate.OnBarClose;
                MaximumBarsLookBack = MaximumBarsLookBack.Infinite;
                ScaleJustification  = NinjaTrader.Gui.Chart.ScaleJustification.Right;

                // EMA plot — color is overridden per bar in OnBarUpdate
                AddPlot(Brushes.White, "EMA");

                // Module toggles
                ModDP  = true; ModEMA = true; ModORB = true;
                ModHTF = true; ModMTF = true; ModSMC = true;

                // DP
                DPMode   = "Both"; PivLen = 10; UseORBdp = true; UseMid = true;
                ShowR    = true;   ShowTP = true; ShowDay = true;
                ExtBars  = 300;   LblOff  = 3;
                DpBrush      = Brushes.White;
                BullTpBrush  = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0, 230, 118));
                BearTpBrush  = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(255, 23, 68));
                SwpBrush     = Brushes.Yellow;
                RetraceBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(204, 158, 158, 158));
                SupBrush     = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(176, 190, 197));
                DayBrush     = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0, 188, 212));

                // EMA
                EmaLen    = 21; EmaSrc = "OHLC/4"; EmaWidth = 2; ColorCndl = true;
                EmaBullBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0, 128, 128));
                EmaBearBrush = Brushes.Red;

                // ORB/PDD
                OrbBrush = Brushes.White;  OrbLineW = 2; ShowORBLabels = true;
                PddBrush = Brushes.Fuchsia; PddLineW = 2; ShowPDDLabel  = true;

                // HTF1
                Htf1TF = "60"; Htf1Count = 10; Htf1Width = 3; Htf1Gap = 1;
                Htf1Right = 15; Htf1Labels = true;
                Htf1BullBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(216, 0, 128, 128));
                Htf1BearBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(216, 128, 0, 0));
                Htf1WickBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(204, 128, 128, 128));

                // HTF2
                ShowHTF2 = true; Htf2TF = "W"; Htf2Count = 4; Htf2Width = 7;
                Htf2Gap  = 3;    Htf2Right = 100; Htf2Labels = true;
                Htf2BullBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(191, 0, 128, 0));
                Htf2BearBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(191, 192, 0, 0));
                Htf2WickBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(178, 192, 192, 192));

                // MTF
                MtfFastLen = 9; MtfSlowLen = 21;
                MtfShow1m = true; MtfShow3m = true; MtfShow5m = true; MtfShow15m = true;
                MtfShow1h = true; MtfShow4h = true; MtfShowD  = true; MtfShowW   = true;
                MtfBullBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(38, 166, 154));
                MtfBearBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(239, 83, 80));

                // SMC
                SmcMode = "Historical"; SmcStyleStr = "Colored"; SmcColorCandles = false;
                ShowInternals = true; IntBullFilter = "All"; IntBearFilter = "All";
                IntConfluenceFilter = false;
                IntBullBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(8, 153, 129));
                IntBearBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(242, 54, 69));
                ShowSwingStruct = true; SwBullFilter = "All"; SwBearFilter = "All";
                SwBullBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(8, 153, 129));
                SwBearBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(242, 54, 69));
                ShowSwingPts = false; SwingLength = 50; ShowHighLowSwings = true;
                ShowIntOB = true; IntOBSize = 5; ShowSwOB = false; SwOBSize = 5;
                OBFilter = "Atr"; OBMitigation = "HighLow";
                IntBullOBBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(51,  49, 121, 245));
                IntBearOBBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(51, 247, 124, 128));
                SwBullOBBrush  = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(51,  24,  72, 204));
                SwBearOBBrush  = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(51, 178,  40,  51));
                ShowEqHL = true; EqHLLength = 3; EqHLThreshold = 0.1;
                ShowFVG  = false;
                FVGBullBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(77,   0, 255, 104));
                FVGBearBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(77, 255,   0,   8));
                ShowDailyLvl = false; ShowWeeklyLvl = false; ShowMonthlyLvl = false;
                ShowPDZ      = false;
                PremiumBrush  = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(242, 54, 69));
                DiscountBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(8, 153, 129));
            }
            else if (State == State.Configure)
            {
                // HTF1, HTF2
                AddHTFSeries(Htf1TF); // BarsArray[1]
                AddHTFSeries(Htf2TF); // BarsArray[2]
                // MTF series [3..10]
                AddDataSeries(BarsPeriodType.Minute, 1);
                AddDataSeries(BarsPeriodType.Minute, 3);
                AddDataSeries(BarsPeriodType.Minute, 5);
                AddDataSeries(BarsPeriodType.Minute, 15);
                AddDataSeries(BarsPeriodType.Minute, 60);
                AddDataSeries(BarsPeriodType.Minute, 240);
                AddDataSeries(BarsPeriodType.Day, 1);
                AddDataSeries(BarsPeriodType.Week, 1);
            }
            else if (State == State.Terminated)
            {
                dwFactory?.Dispose();
                dwFactory = null;
            }
            else if (State == State.DataLoaded)
            {
                emaBullSeries = new Series<double>(this);
                emaValSeries  = new Series<double>(this);
                emaK          = 2.0 / (EmaLen + 1);
                atr200        = ATR(200);
                dwFactory     = new SharpDX.DirectWrite.Factory();

                // MTF EMAs
                for (int i = 0; i < 8; i++)
                {
                    int si = i + IDX_MTF0;
                    if (CurrentBars.Length > si)
                    {
                        mtfFast[i] = EMA(Closes[si], MtfFastLen);
                        mtfSlow[i] = EMA(Closes[si], MtfSlowLen);
                    }
                }
            }
        }

        private void AddHTFSeries(string tf)
        {
            tf = tf.Trim().ToUpper();
            if      (tf == "D")               AddDataSeries(BarsPeriodType.Day,   1);
            else if (tf == "W")               AddDataSeries(BarsPeriodType.Week,  1);
            else if (tf == "M")               AddDataSeries(BarsPeriodType.Month, 1);
            else if (int.TryParse(tf, out int m)) AddDataSeries(BarsPeriodType.Minute, m);
            else                              AddDataSeries(BarsPeriodType.Minute, 60);
        }

        // ─────────────────────────────────────────────────────────────
        //  OnBarUpdate
        // ─────────────────────────────────────────────────────────────
        protected override void OnBarUpdate()
        {
            if (BarsInProgress == IDX_HTF1)
            {
                UpdateHTFBuffer(h1O, h1H, h1L, h1C, ref h1Count, MAX_HTF1);
                return;
            }
            if (BarsInProgress == IDX_HTF2)
            {
                UpdateHTFBuffer(h2O, h2H, h2L, h2C, ref h2Count, MAX_HTF2);
                return;
            }
            if (BarsInProgress != 0) return; // MTF EMAs update automatically

            if (CurrentBar < Math.Max(PivLen * 2, 200)) return;

            // ── Session flags (ET) ──
            DateTime barET = ToET(Time[0]);
            int      hh    = barET.Hour, mm = barET.Minute;
            bool isMidnight  = hh == 0  && mm == 0;
            bool isORBBar    = hh == 9  && mm == 45;
            bool isPreORB    = hh < 9   || (hh == 9 && mm < 45);
            bool inORBWin    = hh == 9  && mm >= 30 && mm < 45;
            bool inRTH       = (hh > 9  || (hh == 9 && mm >= 30)) && (hh < 16);
            bool in1600Blk   = hh == 16 && mm < 15;
            bool newRTHDay   = inRTH  && (CurrentBar < 2 || !WasInRTH(1));
            bool orbJustEnded= !inORBWin && (CurrentBar >= 1 && WasInORB(1));
            bool rthJustEnded= !inRTH   && (CurrentBar >= 1 && WasInRTH(1));
            bool at1600      = in1600Blk && (CurrentBar < 1 || !WasIn1600(1));

            // ── Module 1: DP Pivots ──
            if (ModDP)
            {
                // Dynamic pivot detection (confirmed pivLen bars later)
                bool pivH = IsPivotHigh(PivLen);
                bool pivL = IsPivotLow(PivLen);
                if (pivH) dynDP1 = High[PivLen];
                if (pivL) dynDP0 = Low[PivLen];

                // Session pivot (overnight range → lock at 9:45)
                if (isMidnight)
                { ovHi = High[0]; ovLo = Low[0]; }
                else if (isPreORB && !isMidnight && !double.IsNaN(ovHi))
                { ovHi = Math.Max(ovHi, High[0]); ovLo = Math.Min(ovLo, Low[0]); }

                if (isORBBar && UseORBdp)
                { sDP0 = ovLo; sDP1 = ovHi; }

                if (isMidnight && UseMid && !UseORBdp)
                { sDP0 = Low[0]; sDP1 = High[0]; }

                // Rebuild DP level list on every bar (fast, purely arithmetic)
                RebuildDPLevels();
            }

            // ── Module 2: EMA ──
            if (ModEMA)
            {
                double src     = GetEmaSourceValue();
                double prevEma = CurrentBar > 0 ? emaValSeries[1] : src;
                double ema     = CurrentBar == 0 ? src : emaK * src + (1 - emaK) * prevEma;
                emaValSeries[0] = ema;

                bool isBull = src >= ema;
                emaBullSeries[0] = isBull ? 1.0 : 0.0;

                // Plot the EMA line with bull/bear color
                Values[0][0]      = ema;
                PlotBrushes[0][0] = isBull ? EmaBullBrush : EmaBearBrush;

                if (ColorCndl && !SmcColorCandles)
                {
                    BarBrushes[0]           = isBull ? EmaBullBrush : EmaBearBrush;
                    CandleOutlineBrushes[0] = isBull ? EmaBullBrush : EmaBearBrush;
                }
            }

            // ── Module 3: ORB + PDD ──
            if (ModORB)
            {
                if (newRTHDay)
                {
                    orbHi = double.NaN; orbLo = double.NaN;
                    orbStartBar = CurrentBar;
                }
                if (inORBWin)
                {
                    orbHi = double.IsNaN(orbHi) ? High[0] : Math.Max(orbHi, High[0]);
                    orbLo = double.IsNaN(orbLo) ? Low[0]  : Math.Min(orbLo, Low[0]);
                }
                if (orbJustEnded && !double.IsNaN(orbHi))
                    orbEndBar = CurrentBar;

                if (at1600)
                {
                    pddPrice = Open[0];
                    pddBar   = CurrentBar;
                }
            }

            // ── Module 5: MTF bull/bear ──
            if (ModMTF)
            {
                for (int i = 0; i < 8; i++)
                {
                    if (mtfFast[i] != null && mtfSlow[i] != null)
                        mtfBull[i] = mtfFast[i][0] > mtfSlow[i][0];
                }
            }

            // ── Module 6: SMC ──
            smcCandleBull = false; smcCandleBear = false;
            if (ModSMC)
            {
                double atr = atr200[0];

                // Parsed high/low for OB
                bool highVol = (High[0] - Low[0]) >= 2 * atr;
                parsedH.Add(highVol ? Low[0]  : High[0]);
                parsedL.Add(highVol ? High[0] : Low[0]);

                // Trailing extremes
                if (ShowHighLowSwings || ShowPDZ)
                    UpdateTrailing();

                // Structure detection
                SmcGetCurrentStructure(SwingLength,  false, false); // swing
                SmcGetCurrentStructure(5,            false, true);  // internal (sz=5)
                if (ShowEqHL)
                    SmcGetCurrentStructure(EqHLLength, true, false); // equal HL

                // Structure display (BOS/CHoCH)
                if (ShowInternals || ShowIntOB || SmcColorCandles)
                    SmcDisplayStructure(true);
                if (ShowSwingStruct || ShowSwOB || ShowHighLowSwings)
                    SmcDisplayStructure(false);

                // FVG detection
                if (ShowFVG)
                    DetectFVG();

                // OB mitigation
                if (ShowIntOB) MitigateOBs(intOBs);
                if (ShowSwOB)  MitigateOBs(swOBs);

                // SMC candle coloring
                if (SmcColorCandles)
                {
                    bool isBull = intBias == BULLISH;
                    BarBrushes[0]           = isBull ? SwBullBrush : SwBearBrush;
                    CandleOutlineBrushes[0] = isBull ? SwBullBrush : SwBearBrush;
                }

                // SMC HTF levels (update daily/weekly/monthly pivot H/L)
                UpdateSMCHTFLevels();
            }
        }

        // ─────────────────────────────────────────────────────────────
        //  Session helpers
        // ─────────────────────────────────────────────────────────────
        private DateTime ToET(DateTime t)
        {
            try { return TimeZoneInfo.ConvertTime(t, TZ_ET); }
            catch { return t; }
        }

        private bool WasInRTH(int barsAgo)
        {
            if (CurrentBar < barsAgo) return false;
            DateTime et = ToET(Time[barsAgo]);
            int h = et.Hour, m = et.Minute;
            return (h > 9 || (h == 9 && m >= 30)) && h < 16;
        }
        private bool WasInORB(int barsAgo)
        {
            if (CurrentBar < barsAgo) return false;
            DateTime et = ToET(Time[barsAgo]);
            return et.Hour == 9 && et.Minute >= 30 && et.Minute < 45;
        }
        private bool WasIn1600(int barsAgo)
        {
            if (CurrentBar < barsAgo) return false;
            DateTime et = ToET(Time[barsAgo]);
            return et.Hour == 16 && et.Minute < 15;
        }

        // ─────────────────────────────────────────────────────────────
        //  Pivot detection
        // ─────────────────────────────────────────────────────────────
        private bool IsPivotHigh(int len)
        {
            if (CurrentBar < len * 2) return false;
            double pivot = High[len];
            for (int i = 0; i < len; i++)
                if (High[i] >= pivot) return false;      // right side
            for (int i = len + 1; i <= len * 2; i++)
                if (High[i] >= pivot) return false;      // left side
            return true;
        }

        private bool IsPivotLow(int len)
        {
            if (CurrentBar < len * 2) return false;
            double pivot = Low[len];
            for (int i = 0; i < len; i++)
                if (Low[i] <= pivot) return false;
            for (int i = len + 1; i <= len * 2; i++)
                if (Low[i] <= pivot) return false;
            return true;
        }

        // ─────────────────────────────────────────────────────────────
        //  EMA source value
        // ─────────────────────────────────────────────────────────────
        private double GetEmaSourceValue()
        {
            switch (EmaSrc)
            {
                case "HLC/3":  return (High[0] + Low[0] + Close[0]) / 3.0;
                case "HLCC/4": return (High[0] + Low[0] + Close[0] * 2) / 4.0;
                case "OHLC/4": return (Open[0] + High[0] + Low[0] + Close[0]) / 4.0;
                default:       return Close[0];
            }
        }

        // ─────────────────────────────────────────────────────────────
        //  HTF buffer update
        // ─────────────────────────────────────────────────────────────
        private void UpdateHTFBuffer(double[] oA, double[] hA, double[] lA, double[] cA,
                                     ref int count, int maxN)
        {
            if (!IsFirstTickOfBar) return;
            // Shift buffer right (oldest at end, newest at [0])
            int newCount = Math.Min(count + 1, maxN);
            for (int i = newCount - 1; i > 0; i--)
            { oA[i] = oA[i-1]; hA[i] = hA[i-1]; lA[i] = lA[i-1]; cA[i] = cA[i-1]; }
            oA[0] = Open[1]; hA[0] = High[1]; lA[0] = Low[1]; cA[0] = Close[1];
            count = newCount;
        }

        // ─────────────────────────────────────────────────────────────
        //  DP Fib level rebuild
        // ─────────────────────────────────────────────────────────────
        private void RebuildDPLevels()
        {
            dpLevels.Clear();
            bool doDyn  = DPMode == "Dynamic" || DPMode == "Both";
            bool doSess = (DPMode == "Session" || DPMode == "Both") && ShowDay;

            // Geometry offsets (mirrors Pine's panel layout)
            int htf1PL  = ModHTF ? Htf1Right : 3;
            int htf1PR  = ModHTF ? Htf1Right + Htf1Count * (Htf1Width + Htf1Gap) : 3;
            int dynXEnd = Math.Max(htf1PL - 3, 3);
            int dayXFrom= htf1PR + 5;
            int dayXTo  = dayXFrom + ExtBars;

            if (doDyn && !double.IsNaN(dynDP0) && !double.IsNaN(dynDP1))
            {
                bool bull = dynDP1 >= dynDP0;
                var  tc   = bull ? BullTpBrush : BearTpBrush;
                var  dp1b = bull ? "ONH" : "ONL";
                AddDP(dynDP0, DpBrush,    "DP-0",   true,  "",    0, dynXEnd);
                AddDP(dynDP1, DpBrush,    $"DP-1 [{dp1b}]", false, "", 0, dynXEnd);
                CalcAndAddDP(dynDP0, dynDP1, bull, tc, 0, dynXEnd, "");
            }
            if (doSess && !double.IsNaN(sDP0) && !double.IsNaN(sDP1))
            {
                bool bull = sDP1 >= sDP0;
                var  tc   = DayBrush;
                CalcAndAddDP(sDP0, sDP1, bull, tc, dayXFrom, dayXTo, "DAY ");
            }
        }

        private void CalcAndAddDP(double dp0, double dp1, bool bull,
                                   System.Windows.Media.Brush tc,
                                   int x0, int x1, string prefix)
        {
            double rng = Math.Abs(dp1 - dp0);
            double dir = dp1 >= dp0 ? 1.0 : -1.0;
            if (ShowR)
            {
                AddDP(dp0 + dir*rng*SUP_C, SupBrush,     prefix+"SUPPORT", true,  "", x0, x1);
                AddDP(dp0 + dir*rng*R1_C,  RetraceBrush, prefix+"R1",      true,  "", x0, x1);
                AddDP(dp0 + dir*rng*R2_C,  RetraceBrush, prefix+"R2",      false, "", x0, x1);
                AddDP(dp0 + dir*rng*R3_C,  RetraceBrush, prefix+"R3",      true,  "", x0, x1);
                AddDP(dp0 + dir*rng*R4_C,  RetraceBrush, prefix+"R4",      true,  "", x0, x1);
            }
            if (ShowTP)
            {
                AddDP(dp1 + dir*rng*SWP_C, SwpBrush, prefix+"SWEEP", true, "", x0, x1);
                for (int n = 1; n <= 8; n++)
                {
                    double fib = n == 1 ? TP1_C : n == 2 ? TP2_C : n == 3 ? TP3_C
                               : n == 4 ? TP4_C : n == 5 ? TP5_C : n == 6 ? TP6_C
                               : n == 7 ? TP7_C : TP8_C;
                    AddDP(dp1 + dir*rng*fib, tc, $"{prefix}TP {n}", true, "", x0, x1);
                }
            }
        }

        private void AddDP(double price, System.Windows.Media.Brush brush,
                            string lbl, bool dashed, string badge, int x0, int x1)
        {
            if (double.IsNaN(price)) return;
            var col = (brush as System.Windows.Media.SolidColorBrush)?.Color ?? Colors.White;
            string full = string.IsNullOrEmpty(badge)
                ? $"{lbl}  ({price:F2})"
                : $"{lbl}  ({price:F2})  [{badge}]";
            dpLevels.Add(new DPLevel
            {
                Price      = price,
                Color      = col,
                Label      = full,
                Dashed     = dashed,
                XFromBars  = x0,
                XToBars    = x1 < 0 ? x0 + ExtBars : x1
            });
        }

        // ─────────────────────────────────────────────────────────────
        //  SMC: leg direction detector (mirrors smcLeg in Pine)
        // ─────────────────────────────────────────────────────────────
        private int SmcLeg(int sz, ref int prevLeg)
        {
            if (CurrentBar < sz) return prevLeg < 0 ? 0 : prevLeg;

            double pivotHi = High[sz];
            double pivotLo = Low[sz];
            double maxSince = double.MinValue, minSince = double.MaxValue;
            for (int i = 0; i < sz; i++)
            { maxSince = Math.Max(maxSince, High[i]); minSince = Math.Min(minSince, Low[i]); }

            int leg = prevLeg < 0 ? 0 : prevLeg;
            if (pivotHi > maxSince)       leg = 0; // bearish leg (just printed a high)
            else if (pivotLo < minSince)  leg = 1; // bullish leg (just printed a low)
            return leg;
        }

        // ─────────────────────────────────────────────────────────────
        //  SMC: structure update  (mirrors smcGetCurrentStructure)
        // ─────────────────────────────────────────────────────────────
        private void SmcGetCurrentStructure(int sz, bool equalHL, bool isInternal)
        {
            int prevLegRef = isInternal ? prevIntLeg : equalHL ? prevEqLeg : prevSwLeg;
            int leg        = SmcLeg(sz, ref prevLegRef);
            bool newPivot  = prevLegRef >= 0 && leg != prevLegRef;
            bool pivotLow  = newPivot && leg == 1;   // changed to bullish leg → new low confirmed
            bool pivotHigh = newPivot && leg == 0;   // changed to bearish leg → new high confirmed

            if (isInternal) prevIntLeg = leg;
            else if (equalHL) prevEqLeg = leg;
            else prevSwLeg = leg;

            if (!newPivot) return;

            double atr = atr200[0];
            int    pivBar  = CurrentBar - sz;

            if (pivotLow)
            {
                SMCPivot p = isInternal ? intLow : equalHL ? eqLow : swLow;
                double lvl = Low[sz];

                if (equalHL && !double.IsNaN(p.Current)
                    && Math.Abs(p.Current - lvl) < EqHLThreshold * atr)
                {
                    eqHLList.Add(new EqHLEvt
                    { FromBar=p.BarIdx, ToBar=pivBar, Price=lvl, IsHigh=false });
                }

                p.Last    = p.Current;
                p.Current = lvl;
                p.Crossed = false;
                p.BarIdx  = pivBar;

                if (!isInternal && !equalHL)
                { trailBot = double.IsNaN(trailBot) ? lvl : Math.Min(trailBot, lvl);
                  trailBotBar = pivBar; }

                if (ShowSwingPts && !isInternal && !equalHL && !double.IsNaN(p.Last))
                    swPtList.Add(new SwingLabel
                    { BarIdx=pivBar, Price=lvl,
                      Tag=(lvl < p.Last ? "LL" : "HL"), IsHigh=false });
            }
            else if (pivotHigh)
            {
                SMCPivot p = isInternal ? intHigh : equalHL ? eqHigh : swHigh;
                double lvl = High[sz];

                if (equalHL && !double.IsNaN(p.Current)
                    && Math.Abs(p.Current - lvl) < EqHLThreshold * atr)
                {
                    eqHLList.Add(new EqHLEvt
                    { FromBar=p.BarIdx, ToBar=pivBar, Price=lvl, IsHigh=true });
                }

                p.Last    = p.Current;
                p.Current = lvl;
                p.Crossed = false;
                p.BarIdx  = pivBar;

                if (!isInternal && !equalHL)
                { trailTop = double.IsNaN(trailTop) ? lvl : Math.Max(trailTop, lvl);
                  trailTopBar = pivBar; }

                if (ShowSwingPts && !isInternal && !equalHL && !double.IsNaN(p.Last))
                    swPtList.Add(new SwingLabel
                    { BarIdx=pivBar, Price=lvl,
                      Tag=(lvl > p.Last ? "HH" : "LH"), IsHigh=true });
            }
        }

        // ─────────────────────────────────────────────────────────────
        //  SMC: display structure (BOS / CHoCH) + store OBs
        // ─────────────────────────────────────────────────────────────
        private void SmcDisplayStructure(bool isInternal)
        {
            SMCPivot  ph    = isInternal ? intHigh : swHigh;
            SMCPivot  pl    = isInternal ? intLow  : swLow;
            int       bias  = isInternal ? intBias : swBias;
            string    bFilter  = isInternal ? IntBullFilter : SwBullFilter;
            string    beFilter = isInternal ? IntBearFilter : SwBearFilter;

            // Bullish cross
            if (!double.IsNaN(ph.Current) && !ph.Crossed && Close[0] > ph.Current)
            {
                bool  isCHoCH = bias == BEARISH;
                string tag    = isCHoCH ? "CHoCH" : "BOS";
                bool  show    = isInternal ? ShowInternals : ShowSwingStruct;
                bool  pass    = bFilter == "All"
                             || (bFilter == "BOS"   && !isCHoCH)
                             || (bFilter == "CHoCH" &&  isCHoCH);

                ph.Crossed = true;
                if (isInternal) intBias = BULLISH; else swBias = BULLISH;

                if (show && pass)
                    structList.Add(new StructEvt
                    { FromBar=ph.BarIdx, ToBar=CurrentBar, Price=ph.Current,
                      IsBOS=!isCHoCH, Bull=true, Internal=isInternal });

                if ((isInternal && ShowIntOB) || (!isInternal && ShowSwOB))
                    StoreOB(ph, isInternal, BULLISH);
            }

            // Bearish cross
            if (!double.IsNaN(pl.Current) && !pl.Crossed && Close[0] < pl.Current)
            {
                bool  isCHoCH = bias == BULLISH;
                string tag    = isCHoCH ? "CHoCH" : "BOS";
                bool  show    = isInternal ? ShowInternals : ShowSwingStruct;
                bool  pass    = beFilter == "All"
                             || (beFilter == "BOS"   && !isCHoCH)
                             || (beFilter == "CHoCH" &&  isCHoCH);

                pl.Crossed = true;
                if (isInternal) intBias = BEARISH; else swBias = BEARISH;

                if (show && pass)
                    structList.Add(new StructEvt
                    { FromBar=pl.BarIdx, ToBar=CurrentBar, Price=pl.Current,
                      IsBOS=!isCHoCH, Bull=false, Internal=isInternal });

                if ((isInternal && ShowIntOB) || (!isInternal && ShowSwOB))
                    StoreOB(pl, isInternal, BEARISH);
            }
        }

        private void StoreOB(SMCPivot pivot, bool isInternal, int bias)
        {
            List<OBEntry> list = isInternal ? intOBs : swOBs;
            int maxSize = isInternal ? IntOBSize : SwOBSize;

            int start = pivot.BarIdx;
            int end   = CurrentBar;
            int count = end - start;
            if (count <= 0 || start < 0) return;

            // Find the extreme bar in the range
            int bestBar = start;
            if (bias == BEARISH)
            {
                double maxH = double.MinValue;
                for (int i = 0; i < count && i < parsedH.Count; i++)
                {
                    int idx = parsedH.Count - 1 - (CurrentBar - start - i);
                    if (idx < 0 || idx >= parsedH.Count) continue;
                    if (parsedH[idx] > maxH) { maxH = parsedH[idx]; bestBar = start + i; }
                }
            }
            else
            {
                double minL = double.MaxValue;
                for (int i = 0; i < count && i < parsedL.Count; i++)
                {
                    int idx = parsedL.Count - 1 - (CurrentBar - start - i);
                    if (idx < 0 || idx >= parsedL.Count) continue;
                    if (parsedL[idx] < minL) { minL = parsedL[idx]; bestBar = start + i; }
                }
            }

            double hi = High[CurrentBar - bestBar];
            double lo = Low[CurrentBar  - bestBar];

            var ob = new OBEntry { Hi=hi, Lo=lo, BarIdx=bestBar, Bias=bias };
            list.Insert(0, ob);
            while (list.Count > maxSize * 4) list.RemoveAt(list.Count - 1);
        }

        private void MitigateOBs(List<OBEntry> list)
        {
            bool byClose = OBMitigation == "Close";
            for (int i = list.Count - 1; i >= 0; i--)
            {
                var ob = list[i];
                bool hit = ob.Bias == BEARISH
                    ? (byClose ? Close[0] > ob.Hi : High[0] > ob.Hi)
                    : (byClose ? Close[0] < ob.Lo : Low[0]  < ob.Lo);
                if (hit) list.RemoveAt(i);
            }
        }

        // ─────────────────────────────────────────────────────────────
        //  SMC: FVG detection
        // ─────────────────────────────────────────────────────────────
        private void DetectFVG()
        {
            if (CurrentBar < 2) return;
            double c1 = Close[1], o1 = Open[1];
            double h0 = High[0],  l0 = Low[0];
            double h2 = High[2],  l2 = Low[2];

            bool bullFVG = l0 > h2 && c1 > h2;
            bool bearFVG = h0 < l2 && c1 < l2;

            if (bullFVG)
                fvgList.Insert(0, new FVGEntry
                { Top=l0, Bot=h2, Bias=BULLISH,
                  LeftBar=CurrentBar-1, RightBar=CurrentBar });
            if (bearFVG)
                fvgList.Insert(0, new FVGEntry
                { Top=l2, Bot=h0, Bias=BEARISH,
                  LeftBar=CurrentBar-1, RightBar=CurrentBar });

            // Mitigate filled FVGs
            for (int i = fvgList.Count - 1; i >= 0; i--)
            {
                var f = fvgList[i];
                bool filled = f.Bias == BULLISH ? Low[0]  < f.Bot
                                                : High[0] > f.Top;
                if (filled) fvgList.RemoveAt(i);
            }
        }

        // ─────────────────────────────────────────────────────────────
        //  SMC: trailing extremes
        // ─────────────────────────────────────────────────────────────
        private void UpdateTrailing()
        {
            if (double.IsNaN(trailTop) || High[0] > trailTop)
            { trailTop = High[0]; trailTopBar = CurrentBar; }
            if (double.IsNaN(trailBot) || Low[0] < trailBot)
            { trailBot = Low[0];  trailBotBar = CurrentBar; }
        }

        // ─────────────────────────────────────────────────────────────
        //  SMC: HTF levels (daily/weekly/monthly pivot H/L)
        // ─────────────────────────────────────────────────────────────
        private void UpdateSMCHTFLevels()
        {
            DateTime et = ToET(Time[0]);
            bool newDay   = et.Hour == 0 && et.Minute == 0;
            bool newWeek  = et.DayOfWeek == DayOfWeek.Monday && newDay;
            bool newMonth = et.Day == 1 && newDay;

            // Previous day's high/low: track rolling
            if (ShowDailyLvl)
            {
                if (double.IsNaN(smcDH) || High[0] > smcDH)
                { smcDH = High[0]; smcDHBar = CurrentBar; }
                if (double.IsNaN(smcDL) || Low[0]  < smcDL)
                { smcDL = Low[0];  smcDLBar = CurrentBar; }
            }
            if (ShowWeeklyLvl)
            {
                if (double.IsNaN(smcWH) || High[0] > smcWH)
                { smcWH = High[0]; smcWHBar = CurrentBar; }
                if (double.IsNaN(smcWL) || Low[0]  < smcWL)
                { smcWL = Low[0];  smcWLBar = CurrentBar; }
            }
            if (ShowMonthlyLvl)
            {
                if (double.IsNaN(smcMH) || High[0] > smcMH)
                { smcMH = High[0]; smcMHBar = CurrentBar; }
                if (double.IsNaN(smcML) || Low[0]  < smcML)
                { smcML = Low[0];  smcMLBar = CurrentBar; }
            }
        }

        // ─────────────────────────────────────────────────────────────
        //  OnRender — all custom drawing
        // ─────────────────────────────────────────────────────────────
        protected override void OnRender(ChartControl chartControl, ChartScale chartScale)
        {
            if (Bars == null || ChartBars == null) return;
            var rt = RenderTarget;
            if (rt == null) return;

            int    lastBar    = ChartBars.ToIndex;
            double lastBarX   = chartControl.GetXByBarIndex(ChartBars, lastBar);
            double prevBarX   = lastBar > 0 ? chartControl.GetXByBarIndex(ChartBars, lastBar - 1) : lastBarX - 10;
            double barSpacing = lastBarX - prevBarX;
            if (barSpacing <= 0) barSpacing = 8;

            // ── ① DP Fib Levels ──────────────────────────────────────
            if (ModDP)
            {
                foreach (var lvl in dpLevels)
                {
                    float x1 = (float)(lastBarX + lvl.XFromBars * barSpacing);
                    float x2 = (float)(lastBarX + lvl.XToBars   * barSpacing);
                    float y  = (float)chartScale.GetYByValue(lvl.Price);
                    using var br  = new SharpDX.Direct2D1.SolidColorBrush(rt,
                        ToD2DColor(lvl.Color));
                    using var dashStyle = lvl.Dashed
                        ? new StrokeStyle(rt.Factory,
                            new StrokeStyleProperties { DashStyle = DXDash.Dash })
                        : new StrokeStyle(rt.Factory,
                            new StrokeStyleProperties { DashStyle = DXDash.Solid });
                    rt.DrawLine(new Vector2(x1, y), new Vector2(x2, y), br, 1f, dashStyle);

                    // Label
                    if (!string.IsNullOrEmpty(lvl.Label))
                    {
                        float lblX = x1 + (float)(LblOff * barSpacing);
                        DrawTextAt(rt, lvl.Label, lblX, y - 7, br, 10f);
                    }
                }
            }

            // ── ③ ORB + PDD ───────────────────────────────────────────
            if (ModORB)
            {
                if (!double.IsNaN(orbHi) && orbStartBar >= 0)
                {
                    float xStart = (float)chartControl.GetXByBarIndex(ChartBars, orbStartBar);
                    float xEnd   = orbEndBar > 0
                        ? (float)(lastBarX + 2 * barSpacing)
                        : (float)(lastBarX + 2 * barSpacing);
                    float yH = (float)chartScale.GetYByValue(orbHi);
                    float yL = (float)chartScale.GetYByValue(orbLo);

                    using var ob = D2DBrush(rt, OrbBrush);
                    using var dashSt = new StrokeStyle(rt.Factory,
                        new StrokeStyleProperties { DashStyle = DXDash.Dash });
                    rt.DrawLine(new Vector2(xStart, yH), new Vector2(xEnd, yH), ob, OrbLineW, dashSt);
                    rt.DrawLine(new Vector2(xStart, yL), new Vector2(xEnd, yL), ob, OrbLineW, dashSt);
                    if (ShowORBLabels)
                    {
                        DrawTextAt(rt, $"ORB H  {orbHi:F2}", xEnd + 2, yH - 7, ob, 10f);
                        DrawTextAt(rt, $"ORB L  {orbLo:F2}", xEnd + 2, yL - 7, ob, 10f);
                    }
                }
                if (!double.IsNaN(pddPrice) && pddBar >= 0)
                {
                    float xStart = (float)chartControl.GetXByBarIndex(ChartBars, pddBar);
                    float xEnd   = (float)(lastBarX + 2 * barSpacing);
                    float yP     = (float)chartScale.GetYByValue(pddPrice);
                    using var pb = D2DBrush(rt, PddBrush);
                    rt.DrawLine(new Vector2(xStart, yP), new Vector2(xEnd, yP), pb, PddLineW);
                    if (ShowPDDLabel)
                        DrawTextAt(rt, $"PDD  {pddPrice:F2}", xEnd + 2, yP - 7, pb, 10f);
                }
            }

            // ── ④ HTF Candle Overlay ──────────────────────────────────
            if (ModHTF)
            {
                RenderHTFCandles(rt, chartScale, lastBarX, barSpacing,
                    h1O, h1H, h1L, h1C, h1Count, Htf1Count, Htf1Width, Htf1Gap,
                    Htf1Right, Htf1Labels, Htf1BullBrush, Htf1BearBrush, Htf1WickBrush);
                if (ShowHTF2)
                    RenderHTFCandles(rt, chartScale, lastBarX, barSpacing,
                        h2O, h2H, h2L, h2C, h2Count, Htf2Count, Htf2Width, Htf2Gap,
                        Htf2Right, Htf2Labels, Htf2BullBrush, Htf2BearBrush, Htf2WickBrush);
            }

            // ── ⑤ MTF Dashboard ───────────────────────────────────────
            if (ModMTF)
                RenderMTFDashboard(rt, chartControl, chartScale);

            // ── ⑥ SMC Elements ────────────────────────────────────────
            if (ModSMC)
            {
                // Fair Value Gaps
                if (ShowFVG)
                    foreach (var f in fvgList)
                    {
                        float x1 = (float)chartControl.GetXByBarIndex(ChartBars, f.LeftBar);
                        float x2 = (float)(lastBarX + 2 * barSpacing);
                        float yT = (float)chartScale.GetYByValue(f.Top);
                        float yB = (float)chartScale.GetYByValue(f.Bot);
                        using var fb = D2DBrush(rt, f.Bias == BULLISH ? FVGBullBrush : FVGBearBrush);
                        rt.FillRectangle(new RectangleF(x1, yT, x2 - x1, yB - yT), fb);
                    }

                // Swing/Internal Order Blocks
                RenderOBs(rt, chartControl, chartScale, lastBarX, barSpacing,
                    intOBs, IntBullOBBrush, IntBearOBBrush, true);
                RenderOBs(rt, chartControl, chartScale, lastBarX, barSpacing,
                    swOBs,  SwBullOBBrush,  SwBearOBBrush,  false);

                // Structure lines (BOS/CHoCH)
                RenderStructure(rt, chartControl, chartScale);

                // EQH/EQL dotted lines
                if (ShowEqHL)
                    foreach (var eq in eqHLList)
                    {
                        float x1 = (float)chartControl.GetXByBarIndex(ChartBars, eq.FromBar);
                        float x2 = (float)chartControl.GetXByBarIndex(ChartBars, eq.ToBar);
                        float y  = (float)chartScale.GetYByValue(eq.Price);
                        var   col = eq.IsHigh ? swBias == BEARISH
                            ? GetBrushColor(SwBearBrush) : GetBrushColor(SwBullBrush)
                            : GetBrushColor(SwBullBrush);
                        using var eb = new SharpDX.Direct2D1.SolidColorBrush(rt, ToD2DColor(col));
                        using var ds = new StrokeStyle(rt.Factory,
                            new StrokeStyleProperties { DashStyle = DXDash.Dot });
                        rt.DrawLine(new Vector2(x1, y), new Vector2(x2, y), eb, 1f, ds);
                        string tag = eq.IsHigh ? "EQH" : "EQL";
                        float mid = (x1 + x2) / 2;
                        DrawTextAt(rt, tag, mid, eq.IsHigh ? y - 14 : y + 2, eb, 9f);
                    }

                // Swing labels (HH/HL/LH/LL)
                if (ShowSwingPts)
                    foreach (var sp in swPtList)
                    {
                        float x = (float)chartControl.GetXByBarIndex(ChartBars, sp.BarIdx);
                        float y = (float)chartScale.GetYByValue(sp.Price);
                        var   col = sp.IsHigh ? GetBrushColor(SwBearBrush) : GetBrushColor(SwBullBrush);
                        using var lb = new SharpDX.Direct2D1.SolidColorBrush(rt, ToD2DColor(col));
                        DrawTextAt(rt, sp.Tag, x, sp.IsHigh ? y - 14 : y + 2, lb, 9f);
                    }

                // Strong/Weak High/Low
                if (ShowHighLowSwings && !double.IsNaN(trailTop) && !double.IsNaN(trailBot))
                {
                    float xRight = (float)(lastBarX + 25 * barSpacing);
                    float yTop   = (float)chartScale.GetYByValue(trailTop);
                    float yBot   = (float)chartScale.GetYByValue(trailBot);
                    float xT     = trailTopBar >= 0
                        ? (float)chartControl.GetXByBarIndex(ChartBars, trailTopBar) : (float)lastBarX;
                    float xB     = trailBotBar >= 0
                        ? (float)chartControl.GetXByBarIndex(ChartBars, trailBotBar) : (float)lastBarX;

                    using var bearC = D2DBrush(rt, SwBearBrush);
                    using var bullC = D2DBrush(rt, SwBullBrush);
                    rt.DrawLine(new Vector2(xT, yTop), new Vector2(xRight, yTop), bearC, 1f);
                    rt.DrawLine(new Vector2(xB, yBot), new Vector2(xRight, yBot), bullC, 1f);
                    string htag = swBias == BEARISH ? "Strong High" : "Weak High";
                    string ltag = swBias == BULLISH ? "Strong Low"  : "Weak Low";
                    DrawTextAt(rt, htag, xRight + 2, yTop - 7, bearC, 9f);
                    DrawTextAt(rt, ltag, xRight + 2, yBot + 2,  bullC, 9f);
                }

                // HTF levels
                if (ShowDailyLvl && !double.IsNaN(smcDH))
                    RenderHTFLevelPair(rt, chartControl, chartScale, lastBarX, barSpacing,
                        smcDHBar, smcDH, smcDLBar, smcDL, "PD H", "PD L",
                        new System.Windows.Media.Color { A=255, R=33, G=87, B=243 });
                if (ShowWeeklyLvl && !double.IsNaN(smcWH))
                    RenderHTFLevelPair(rt, chartControl, chartScale, lastBarX, barSpacing,
                        smcWHBar, smcWH, smcWLBar, smcWL, "PW H", "PW L",
                        new System.Windows.Media.Color { A=255, R=33, G=87, B=243 });
                if (ShowMonthlyLvl && !double.IsNaN(smcMH))
                    RenderHTFLevelPair(rt, chartControl, chartScale, lastBarX, barSpacing,
                        smcMHBar, smcMH, smcMLBar, smcML, "PM H", "PM L",
                        new System.Windows.Media.Color { A=255, R=33, G=87, B=243 });

                // Premium/Discount zones
                if (ShowPDZ && !double.IsNaN(trailTop) && !double.IsNaN(trailBot))
                {
                    float xL  = trailTopBar >= 0
                        ? (float)chartControl.GetXByBarIndex(ChartBars, trailTopBar) : 0;
                    float xR  = (float)lastBarX;
                    double mid  = (trailTop + trailBot) / 2.0;
                    double premT = trailTop;
                    double premB = 0.95 * trailTop + 0.05 * trailBot;
                    double eqT   = 0.525 * trailTop + 0.475 * trailBot;
                    double eqB   = 0.475 * trailTop + 0.525 * trailBot;
                    double disT  = 0.05 * trailTop + 0.95 * trailBot;
                    double disB  = trailBot;
                    DrawZone(rt, chartScale, xL, xR, premT, premB, PremiumBrush, "Premium");
                    DrawZone(rt, chartScale, xL, xR, eqT,   eqB,   SwBullBrush,  "Equilibrium");
                    DrawZone(rt, chartScale, xL, xR, disT,  disB,  DiscountBrush,"Discount");
                }
            }
        }

        // ─────────────────────────────────────────────────────────────
        //  Render helpers
        // ─────────────────────────────────────────────────────────────
        private void RenderHTFCandles(RenderTarget rt, ChartScale scale,
            double lastBarX, double barSpacing,
            double[] oA, double[] hA, double[] lA, double[] cA,
            int available, int cnt, int cW, int cGap, int cRight,
            bool labels, System.Windows.Media.Brush bullBrush,
            System.Windows.Media.Brush bearBrush, System.Windows.Media.Brush wickBrush)
        {
            int draw = Math.Min(cnt, available);
            for (int i = 0; i < draw; i++)
            {
                if (double.IsNaN(oA[i]) || double.IsNaN(cA[i])) continue;
                double o = oA[i], h = hA[i], l = lA[i], c = cA[i];
                bool   isBull = c >= o;
                int    slot   = cnt - 1 - i;  // newest candle closest to chart
                float  xL     = (float)(lastBarX + (cRight + slot * (cW + cGap)) * barSpacing);
                float  xR     = xL + (float)(cW * barSpacing);
                float  xM     = (xL + xR) / 2f;
                float  bTop   = (float)scale.GetYByValue(Math.Max(o, c));
                float  bBot   = (float)scale.GetYByValue(Math.Min(o, c));
                float  wTop   = (float)scale.GetYByValue(h);
                float  wBot   = (float)scale.GetYByValue(l);

                using var body = D2DBrush(rt, isBull ? bullBrush : bearBrush);
                using var wick = D2DBrush(rt, wickBrush);

                if (bBot > bTop + 0.5f)
                    rt.FillRectangle(new RectangleF(xL, bTop, xR - xL, bBot - bTop), body);
                else
                    rt.DrawLine(new Vector2(xL, bTop), new Vector2(xR, bTop), body, 1f);

                rt.DrawLine(new Vector2(xM, wTop), new Vector2(xM, bTop), wick, 1f);
                rt.DrawLine(new Vector2(xM, bBot), new Vector2(xM, wBot), wick, 1f);

                if (labels)
                {
                    string lbl = i == 0 ? "C" : i.ToString();
                    DrawTextAt(rt, lbl, xM - 4, wTop - 13, wick, 8f);
                }
            }
        }

        private void RenderMTFDashboard(RenderTarget rt,
            ChartControl chartControl, ChartScale scale)
        {
            string[] tfLabels = { "1m","3m","5m","15m","1h","4h","D","W" };
            bool[]   shows    = { MtfShow1m,MtfShow3m,MtfShow5m,MtfShow15m,
                                  MtfShow1h,MtfShow4h,MtfShowD,MtfShowW };

            float cellH = 18f, cellW = 55f;
            int   rows  = shows.Count(s => s);
            if (rows == 0) return;

            float totalH = rows * cellH + 4;
            float x0     = (float)(chartControl.ActualWidth  - cellW - 12);
            float y0     = (float)(chartControl.ActualHeight - totalH - 30);

            // Background
            using var bgBrush = new SharpDX.Direct2D1.SolidColorBrush(rt,
                new SharpDX.Color4(0, 0, 0, 0.7f));
            rt.FillRectangle(new RectangleF(x0 - 2, y0 - 2, cellW + 4, totalH), bgBrush);

            int row = 0;
            for (int i = 0; i < 8; i++)
            {
                if (!shows[i]) continue;
                float  yRow = y0 + row * cellH;
                bool   bull = mtfBull[i];
                var    dotC = bull ? GetBrushColor(MtfBullBrush) : GetBrushColor(MtfBearBrush);

                using var dotBr = new SharpDX.Direct2D1.SolidColorBrush(rt,
                    new SharpDX.Color4(dotC.R/255f, dotC.G/255f, dotC.B/255f, dotC.A/255f));
                using var txtBr = new SharpDX.Direct2D1.SolidColorBrush(rt,
                    new SharpDX.Color4(1f, 1f, 1f, 1f));

                DrawTextAt(rt, tfLabels[i], x0 + 2, yRow + 1, txtBr, 10f);
                float dotX = x0 + cellW - 16;
                float dotY = yRow + cellH / 2 - 4;
                rt.FillEllipse(new DXEllipse(new Vector2(dotX, dotY + 4), 4f, 4f), dotBr);
                row++;
            }
        }

        private void RenderOBs(RenderTarget rt, ChartControl cc, ChartScale scale,
            double lastBarX, double barSpacing,
            List<OBEntry> obs,
            System.Windows.Media.Brush bullBrush, System.Windows.Media.Brush bearBrush,
            bool isInternal)
        {
            int maxOBs = isInternal ? IntOBSize : SwOBSize;
            int drawn  = 0;
            foreach (var ob in obs)
            {
                if (drawn >= maxOBs) break;
                float x1 = (float)cc.GetXByBarIndex(ChartBars, ob.BarIdx);
                float x2 = (float)(lastBarX + 2 * barSpacing);
                float yH = (float)scale.GetYByValue(ob.Hi);
                float yL = (float)scale.GetYByValue(ob.Lo);
                using var br = D2DBrush(rt, ob.Bias == BULLISH ? bullBrush : bearBrush);
                rt.FillRectangle(new RectangleF(x1, yH, x2 - x1, yL - yH), br);
                drawn++;
            }
        }

        private void RenderStructure(RenderTarget rt, ChartControl cc, ChartScale scale)
        {
            var toRender = SmcMode == "Present"
                ? (structList.Count > 0
                    ? new List<StructEvt> { structList[structList.Count - 1] }
                    : new List<StructEvt>())
                : structList;

            foreach (var se in toRender)
            {
                float x1 = (float)cc.GetXByBarIndex(ChartBars, se.FromBar);
                float x2 = (float)cc.GetXByBarIndex(ChartBars, se.ToBar);
                float y  = (float)scale.GetYByValue(se.Price);

                System.Windows.Media.Brush brush;
                if (se.Internal) brush = se.Bull ? IntBullBrush : IntBearBrush;
                else             brush = se.Bull ? SwBullBrush  : SwBearBrush;

                using var lb = D2DBrush(rt, brush);
                if (se.Internal)
                {
                    using var ds = new StrokeStyle(rt.Factory,
                        new StrokeStyleProperties { DashStyle = DXDash.Dash });
                    rt.DrawLine(new Vector2(x1, y), new Vector2(x2, y), lb, 1f, ds);
                }
                else
                    rt.DrawLine(new Vector2(x1, y), new Vector2(x2, y), lb, 1.5f);

                string tag  = se.IsBOS ? "BOS" : "CHoCH";
                float  midX = (x1 + x2) / 2;
                DrawTextAt(rt, tag, midX, se.Bull ? y - 13 : y + 2, lb, 9f);
            }
        }

        private void RenderHTFLevelPair(RenderTarget rt, ChartControl cc, ChartScale scale,
            double lastBarX, double barSpacing,
            int hiBar, double hiPrice, int loBar, double loPrice,
            string hiLabel, string loLabel, System.Windows.Media.Color col)
        {
            using var br = new SharpDX.Direct2D1.SolidColorBrush(rt, ToD2DColor(col));
            float xEnd = (float)(lastBarX + 30 * barSpacing);
            if (hiBar >= 0 && !double.IsNaN(hiPrice))
            {
                float xH = (float)cc.GetXByBarIndex(ChartBars, hiBar);
                float yH = (float)scale.GetYByValue(hiPrice);
                rt.DrawLine(new Vector2(xH, yH), new Vector2(xEnd, yH), br, 1f);
                DrawTextAt(rt, hiLabel, xEnd + 2, yH - 7, br, 9f);
            }
            if (loBar >= 0 && !double.IsNaN(loPrice))
            {
                float xL = (float)cc.GetXByBarIndex(ChartBars, loBar);
                float yL = (float)scale.GetYByValue(loPrice);
                rt.DrawLine(new Vector2(xL, yL), new Vector2(xEnd, yL), br, 1f);
                DrawTextAt(rt, loLabel, xEnd + 2, yL + 2, br, 9f);
            }
        }

        private void DrawZone(RenderTarget rt, ChartScale scale,
            float x1, float x2,
            double top, double bot,
            System.Windows.Media.Brush brush, string label)
        {
            if (double.IsNaN(top) || double.IsNaN(bot)) return;
            float yT = (float)scale.GetYByValue(top);
            float yB = (float)scale.GetYByValue(bot);
            using var br = D2DBrush(rt, brush);
            rt.FillRectangle(new RectangleF(x1, yT, x2 - x1, yB - yT), br);
            DrawTextAt(rt, label, x1 + 4, yT + 2, br, 9f);
        }

        // ─────────────────────────────────────────────────────────────
        //  Utility
        // ─────────────────────────────────────────────────────────────
        private void DrawTextAt(RenderTarget rt, string text, float x, float y,
                                 SharpDX.Direct2D1.Brush brush, float size)
        {
            if (dwFactory == null) return;
            using var fmt = new TextFormat(dwFactory, "Arial", size);
            rt.DrawText(text, fmt, new RectangleF(x, y, 200, 20), brush);
        }

        private SharpDX.Direct2D1.SolidColorBrush D2DBrush(
            RenderTarget rt, System.Windows.Media.Brush brush)
        {
            var col = GetBrushColor(brush);
            return new SharpDX.Direct2D1.SolidColorBrush(rt,
                new SharpDX.Color4(col.R/255f, col.G/255f, col.B/255f, col.A/255f));
        }

        private System.Windows.Media.Color GetBrushColor(System.Windows.Media.Brush brush)
        {
            if (brush is System.Windows.Media.SolidColorBrush scb) return scb.Color;
            return Colors.White;
        }

        private SharpDX.Color4 ToD2DColor(System.Windows.Media.Color c)
            => new SharpDX.Color4(c.R/255f, c.G/255f, c.B/255f, c.A/255f);

        // Cached DirectWrite factory — see OnStateChange DataLoaded / Terminated
        private SharpDX.DirectWrite.Factory dwFactory;
    }

}
