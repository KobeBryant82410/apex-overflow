using Godot;
using System;
using System.Collections.Generic;

namespace ApexOverflowNative;

/// <summary>一条实时排名数据。由 HUD 每帧填充，控件内部保存副本用于变化检测。</summary>
public sealed class HudStandingRow
{
    public string Name = "";
    /// <summary>未完赛时显示在右侧的简短状态（例如当前用时）；已完赛时可留空。</summary>
    public string Detail = "";
    public bool IsPlayer;
    public bool Finished;
    public float RaceS;
    public float FinishTime;
    public float GapMeters;
    public Color Accent = LobbyPalette.Cyan;
}

/// <summary>
/// 多车比赛左上角的实时排名列表：展示名次、车手、用时/状态以及相对领跑者的米数差距。
/// 玩家（主人公视角）所在行以强调色底、描边、左侧亮条与 YOU 标签高亮。
/// 全部采用自绘，无每帧节点重建，状态未变化时不触发重绘。
/// </summary>
public sealed partial class HudStandingsWidget : Control
{
    public const float DefaultWidth = 352f;
    private const float HeaderHeight = 40f;
    private const float BottomPadding = 8f;
    private const float MaxRowHeight = 44f;
    private const float RowGap = 3f;
    private const float RightBlockWidth = 124f;

    private readonly List<HudStandingRow> _rows = new();
    private Color _accent = LobbyPalette.Cyan;
    private int _highlightedRank;
    private int _requestedPlayerRank = 1;
    private StyleBoxFlat? _panelStyle;
    private StyleBoxFlat? _playerRowStyle;
    private StyleBoxFlat? _rivalRowStyle;
    private StyleBoxFlat? _rivalRowAltStyle;
    private Color _cachedAccent = Colors.Transparent;

    public IReadOnlyList<HudStandingRow> Rows => _rows;
    public int RowCount => _rows.Count;
    public int HighlightedRank => _highlightedRank;
    public Color AccentColor => _accent;

    public static float HeightForRows(int rowCount)
    {
        int count = Mathf.Clamp(rowCount, 1, 4);
        return HeaderHeight + count * MaxRowHeight + BottomPadding;
    }

    /// <summary>返回某一排名行在控件内的矩形，供布局 / QA 检查行间不重叠。</summary>
    public Rect2 GetRowRect(int index)
    {
        if (index < 0 || index >= Mathf.Max(1, _rows.Count)) return new Rect2();
        float rowHeight = CurrentRowHeight();
        float y = HeaderHeight + index * rowHeight;
        return new Rect2(8f, y, Mathf.Max(0f, Size.X - 16f), Mathf.Max(0f, rowHeight - RowGap));
    }

    public void SetStandings(IReadOnlyList<HudStandingRow>? rows, int playerRank, Color accent)
    {
        int count = rows?.Count ?? 0;
        if (count > 4) count = 4;
        int rank = Mathf.Clamp(playerRank, 1, Mathf.Max(1, count));
        Color safeAccent = accent.A > 0.01f ? accent : LobbyPalette.Cyan;

        bool changed = _requestedPlayerRank != rank || _accent != safeAccent || _rows.Count != count;
        if (!changed && rows != null)
        {
            for (int i = 0; i < count; i++)
            {
                HudStandingRow incoming = rows[i];
                HudStandingRow current = _rows[i];
                if (!SameRow(current, incoming))
                {
                    changed = true;
                    break;
                }
            }
        }
        if (!changed) return;

        _requestedPlayerRank = rank;
        _accent = safeAccent;
        while (_rows.Count < count) _rows.Add(new HudStandingRow());
        if (_rows.Count > count) _rows.RemoveRange(count, _rows.Count - count);
        if (rows != null)
        {
            for (int i = 0; i < count; i++) CopyRow(rows[i], _rows[i]);
        }

        _highlightedRank = 0;
        for (int i = 0; i < _rows.Count; i++)
        {
            if (_rows[i].IsPlayer)
            {
                _highlightedRank = i + 1;
                break;
            }
        }
        if (_highlightedRank <= 0) _highlightedRank = rank;
        QueueRedraw();
    }

    private static bool SameRow(HudStandingRow a, HudStandingRow b)
    {
        return a.IsPlayer == b.IsPlayer
            && a.Finished == b.Finished
            && string.Equals(a.Name, b.Name, StringComparison.Ordinal)
            && string.Equals(a.Detail, b.Detail, StringComparison.Ordinal)
            && Mathf.IsEqualApprox(a.RaceS, b.RaceS, 0.05f)
            && Mathf.IsEqualApprox(a.FinishTime, b.FinishTime, 0.05f)
            && Mathf.IsEqualApprox(a.GapMeters, b.GapMeters, 0.5f)
            && a.Accent == b.Accent;
    }

    private static void CopyRow(HudStandingRow from, HudStandingRow to)
    {
        to.Name = from.Name ?? "";
        to.Detail = from.Detail ?? "";
        to.IsPlayer = from.IsPlayer;
        to.Finished = from.Finished;
        to.RaceS = from.RaceS;
        to.FinishTime = from.FinishTime;
        to.GapMeters = from.GapMeters;
        to.Accent = from.Accent;
    }

    private float CurrentRowHeight()
    {
        int count = Mathf.Max(1, _rows.Count);
        float available = Mathf.Max(count * 30f, Size.Y - HeaderHeight - BottomPadding);
        return Mathf.Clamp(available / count, 30f, MaxRowHeight);
    }

    private void EnsureStyles()
    {
        if (_panelStyle == null || _cachedAccent != _accent ||
            _playerRowStyle == null || _rivalRowStyle == null || _rivalRowAltStyle == null)
        {
            _cachedAccent = _accent;
            _panelStyle = new StyleBoxFlat
            {
                BgColor = new Color(0.010f, 0.019f, 0.038f, 0.86f),
                BorderColor = LobbyPalette.A(_accent, 0.34f),
                BorderWidthLeft = 1,
                BorderWidthRight = 1,
                BorderWidthTop = 1,
                BorderWidthBottom = 1,
                CornerRadiusTopLeft = 14,
                CornerRadiusTopRight = 14,
                CornerRadiusBottomLeft = 14,
                CornerRadiusBottomRight = 14,
                ShadowColor = new Color(0f, 0f, 0f, 0.42f),
                ShadowSize = 10,
                ShadowOffset = new Vector2(0f, 4f),
                AntiAliasing = true,
            };
            _playerRowStyle = new StyleBoxFlat
            {
                BgColor = LobbyPalette.A(_accent, 0.17f),
                BorderColor = LobbyPalette.A(_accent, 0.56f),
                BorderWidthLeft = 1,
                BorderWidthRight = 1,
                BorderWidthTop = 1,
                BorderWidthBottom = 1,
                CornerRadiusTopLeft = 8,
                CornerRadiusTopRight = 8,
                CornerRadiusBottomLeft = 8,
                CornerRadiusBottomRight = 8,
                AntiAliasing = true,
            };
            _rivalRowStyle = new StyleBoxFlat
            {
                BgColor = new Color(0.90f, 0.95f, 1.0f, 0.042f),
                BorderColor = new Color(0.78f, 0.88f, 1.0f, 0.075f),
                BorderWidthLeft = 1,
                BorderWidthRight = 1,
                BorderWidthTop = 1,
                BorderWidthBottom = 1,
                CornerRadiusTopLeft = 8,
                CornerRadiusTopRight = 8,
                CornerRadiusBottomLeft = 8,
                CornerRadiusBottomRight = 8,
                AntiAliasing = true,
            };
            _rivalRowAltStyle = new StyleBoxFlat
            {
                BgColor = new Color(0.90f, 0.95f, 1.0f, 0.022f),
                BorderColor = new Color(0.78f, 0.88f, 1.0f, 0.052f),
                BorderWidthLeft = 1,
                BorderWidthRight = 1,
                BorderWidthTop = 1,
                BorderWidthBottom = 1,
                CornerRadiusTopLeft = 8,
                CornerRadiusTopRight = 8,
                CornerRadiusBottomLeft = 8,
                CornerRadiusBottomRight = 8,
                AntiAliasing = true,
            };
        }
    }

    public override void _Draw()
    {
        float w = Size.X;
        float h = Size.Y;
        if (w < 120f || h < 60f) return;
        EnsureStyles();
        DrawStyleBox(_panelStyle!, new Rect2(0f, 0f, w, h));

        // 标题带：左侧强调条、中文标题、英文副标与玩家当前名次。
        DrawRect(new Rect2(0f, 11f, 3f, 20f), _accent);
        LobbyDraw.TextCenteredV(this, LobbyFonts.CjkMedium, "实时排名", 15f, 20f, 11, LobbyPalette.Text);
        LobbyDraw.TextCenteredV(this, LobbyFonts.Caps, "LIVE STANDINGS", 75f, 20f, 9,
            LobbyPalette.A(LobbyPalette.Muted, 0.82f));
        int shown = Mathf.Max(1, _rows.Count);
        string rankText = _rows.Count == 0 ? "SOLO" : $"P{_highlightedRank} / {shown}";
        LobbyDraw.TextCenteredV(this, LobbyFonts.NumericCaps, rankText, w - 80f, 20f, 10,
            _rows.Count == 0 ? LobbyPalette.MutedDim : _accent, 66f, HorizontalAlignment.Right);
        DrawLine(new Vector2(14f, 35f), new Vector2(w - 14f, 35f), LobbyPalette.A(LobbyPalette.Text, 0.10f), 1f);

        if (_rows.Count == 0)
        {
            LobbyDraw.TextCenteredV(this, LobbyFonts.CjkRegular, "等待对手数据…", 16f, 62f, 11,
                LobbyPalette.A(LobbyPalette.Muted, 0.78f));
            return;
        }

        float rowHeight = CurrentRowHeight();
        float contentW = w - 16f;
        float rightX = w - 10f - RightBlockWidth;
        for (int i = 0; i < _rows.Count; i++)
        {
            HudStandingRow row = _rows[i];
            int rank = i + 1;
            float y = HeaderHeight + i * rowHeight;
            float rowH = Mathf.Max(24f, rowHeight - RowGap);
            var rect = new Rect2(8f, y, contentW, rowH);
            bool isPlayer = row.IsPlayer || (!AnyPlayerFlag() && rank == _highlightedRank);
            StyleBoxFlat rowStyle = isPlayer ? _playerRowStyle! : (i % 2 == 0 ? _rivalRowStyle! : _rivalRowAltStyle!);
            DrawStyleBox(rowStyle, rect);
            if (isPlayer)
            {
                DrawRect(new Rect2(8f, y + 7f, 3f, Mathf.Max(10f, rowH - 14f)), _accent);
            }

            float centerTop = y + rowH * 0.31f;
            float centerBottom = y + rowH * 0.72f;
            Color rankColor = isPlayer ? _accent : (rank == 1 ? new Color("#ffd166") : LobbyPalette.A(LobbyPalette.Text, 0.72f));
            LobbyDraw.TextCenteredV(this, LobbyFonts.Numeric, $"P{rank}", 12f, y + rowH * 0.5f, 12, rankColor, 26f,
                HorizontalAlignment.Center);
            DrawLine(new Vector2(42f, y + 8f), new Vector2(42f, y + rowH - 8f),
                LobbyPalette.A(LobbyPalette.Text, isPlayer ? 0.22f : 0.10f), 1f);

            float nameX = 49f;
            float nameMaxW = Mathf.Max(50f, rightX - nameX - 8f);
            string name = LobbyDraw.Fit(LobbyFonts.CjkMedium, string.IsNullOrWhiteSpace(row.Name) ? $"对手 {rank}" : row.Name,
                isPlayer ? 13 : 12, nameMaxW);
            LobbyDraw.TextCenteredV(this, LobbyFonts.CjkMedium, name, nameX, centerTop, isPlayer ? 13 : 12,
                isPlayer ? Colors.White : LobbyPalette.A(LobbyPalette.Text, 0.90f), nameMaxW);

            string role = isPlayer ? "YOU · 主人公视角" : "对手 · RIVAL";
            Color roleColor = isPlayer ? LobbyPalette.A(_accent, 0.96f) : LobbyPalette.A(LobbyPalette.Muted, 0.76f);
            if (!isPlayer && row.Finished) roleColor = new Color(0.57f, 0.88f, 0.74f, 0.84f);
            role = LobbyDraw.Fit(LobbyFonts.CjkMedium, role, 9, nameMaxW);
            LobbyDraw.TextCenteredV(this, LobbyFonts.CjkMedium, role, nameX, centerBottom, 9, roleColor, nameMaxW);

            bool showFinish = row.Finished && row.FinishTime > 0.01f;
            string primary = showFinish
                ? FormatClock(row.FinishTime)
                : (!string.IsNullOrWhiteSpace(row.Detail) ? row.Detail : FormatClock(row.RaceS));
            string secondary = FormatGap(row.GapMeters, rank == 1);
            Color primaryColor = showFinish
                ? new Color(0.83f, 1.0f, 0.93f, 0.98f)
                : (isPlayer ? Colors.White : LobbyPalette.A(LobbyPalette.Text, 0.88f));
            Color secondaryColor = rank == 1
                ? new Color("#ffd166")
                : (row.GapMeters <= 8f ? new Color(0.55f, 0.95f, 0.82f, 0.94f) : LobbyPalette.A(LobbyPalette.Text, 0.80f));
            primary = LobbyDraw.Fit(LobbyFonts.Numeric, primary, 11, RightBlockWidth);
            secondary = LobbyDraw.Fit(LobbyFonts.CjkMedium, secondary, 10, RightBlockWidth);
            LobbyDraw.TextCenteredV(this, LobbyFonts.Numeric, primary, rightX, centerTop, 11, primaryColor,
                RightBlockWidth, HorizontalAlignment.Right);
            LobbyDraw.TextCenteredV(this, LobbyFonts.CjkMedium, secondary, rightX, centerBottom, 10, secondaryColor,
                RightBlockWidth, HorizontalAlignment.Right);
        }
    }

    private bool AnyPlayerFlag()
    {
        for (int i = 0; i < _rows.Count; i++)
            if (_rows[i].IsPlayer) return true;
        return false;
    }

    private static string FormatClock(float seconds)
    {
        float clamped = Mathf.Max(0f, seconds);
        int minutes = (int)(clamped / 60f);
        float sec = clamped - minutes * 60f;
        return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{minutes:00}:{sec:00.0}");
    }

    public static string FormatGap(float gapMeters, bool leader)
    {
        if (leader) return "领跑 · 0 m";
        float gap = Mathf.Max(0f, gapMeters);
        if (gap >= 1000f)
            return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"落后 {gap / 1000f:0.00} km");
        return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"落后 {Mathf.RoundToInt(gap)} m");
    }
}
