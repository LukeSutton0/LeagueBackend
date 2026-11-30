using Discord;
using League_Backend.Models.Dashboard;
using SkiaSharp;

namespace League_Backend.Services.DiscordBot
{
    /// <summary>
    /// Draws the LP-over-time chart as a PNG for Discord. Same design as the web chart (lp-chart.ts):
    /// step lines, rank gridlines, one fixed color per player, legend + end-of-line labels.
    /// </summary>
    public static class LpChartRenderer
    {
        // Categorical series colors (dark mode), assigned by tracking order and never cycled.
        private static readonly SKColor[] Series =
        [
            SKColor.Parse("#338ced"), SKColor.Parse("#e76624"), SKColor.Parse("#00a888"), SKColor.Parse("#d28e05"),
            SKColor.Parse("#e24d8b"), SKColor.Parse("#0aac23"), SKColor.Parse("#9887ef"), SKColor.Parse("#eb6263"),
        ];
        private static readonly SKColor Overflow = SKColor.Parse("#7a7a7a");
        private static readonly SKColor Surface = SKColor.Parse("#191919");
        private static readonly SKColor Grid = SKColor.Parse("#303030");
        private static readonly SKColor Axis = SKColor.Parse("#474747");
        private static readonly SKColor TextPrimary = SKColor.Parse("#efefef");
        private static readonly SKColor TextSecondary = SKColor.Parse("#9c9c9c");

        private static readonly string[] Tiers = ["Iron", "Bronze", "Silver", "Gold", "Platinum", "Emerald", "Diamond"];
        private static readonly string[] Divisions = ["IV", "III", "II", "I"];
        private const int ApexBase = 2800;

        private const float Width = 800, Height = 420, Scale = 1.5f;
        private const float Left = 96, Top = 44, Bottom = 32;
        private const float DayMs = 86_400_000f;

        public static Color SeriesColor(int index) => ToDiscord(index >= 0 && index < Series.Length ? Series[index] : Overflow);

        private static Color ToDiscord(SKColor c) => new(c.Red, c.Green, c.Blue);

        /// <param name="history">Players to draw (only those with points are drawn).</param>
        /// <param name="colorIndex">Each player's position in the full tracked list, so colors match the website.</param>
        public static byte[] Render(List<LpHistory> history, Func<Guid, int> colorIndex, int days, DateTime nowUtc)
        {
            List<LpHistory> series = history.Where(h => h.Points.Count > 0).ToList();
            long now = new DateTimeOffset(nowUtc).ToUnixTimeMilliseconds();
            bool directLabels = series.Count <= 4;
            float right = directLabels ? 140 : 20;
            float plotW = Width - Left - right;
            float plotH = Height - Top - Bottom;

            // X: the requested window, or from the first snapshot for "all time".
            long x0 = days > 0
                ? now - (long)(days * DayMs)
                : Math.Min(series.Min(s => s.Points[0].Timestamp), now - (long)DayMs);
            float X(long t) => Left + (float)(t - x0) / Math.Max(1, now - x0) * plotW;

            // Y: snapped to divisions (100) or whole tiers (400) so gridlines sit on real ranks.
            int min = series.Min(s => s.Points.Min(p => p.AbsoluteLp));
            int max = series.Max(s => s.Points.Max(p => p.AbsoluteLp));
            int step = max - min > 700 ? 400 : 100;
            min = Math.Max(0, (int)Math.Floor((min - 10) / (double)step) * step);
            max = (int)Math.Ceiling((max + 10) / (double)step) * step;
            if (max - min < 200) max = min + 200;
            float Y(int v) => Top + (1 - (float)(v - min) / (max - min)) * plotH;

            using SKSurface surface = SKSurface.Create(new SKImageInfo((int)(Width * Scale), (int)(Height * Scale)));
            SKCanvas canvas = surface.Canvas;
            canvas.Scale(Scale);
            canvas.Clear(Surface);

            SKTypeface typeface = SKTypeface.FromFamilyName("Segoe UI") ?? SKTypeface.Default;
            using SKFont tickFont = new(typeface, 12);
            using SKFont labelFont = new(typeface, 13);
            using SKPaint text = new() { IsAntialias = true };
            using SKPaint line = new() { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1 };

            // Rank gridlines + labels.
            for (int v = min; v <= max; v += step)
            {
                line.Color = Grid;
                canvas.DrawLine(Left, Y(v), Left + plotW, Y(v), line);
                string label = v >= ApexBase ? $"Master+ {v - ApexBase}" : step == 400 ? Tiers[v / 400] : $"{Tiers[v / 400]} {Divisions[v % 400 / 100]}";
                text.Color = TextSecondary;
                canvas.DrawText(label, Left - 8, Y(v) + 4, SKTextAlign.Right, tickFont, text);
            }
            line.Color = Axis;
            canvas.DrawLine(Left, Top + plotH, Left + plotW, Top + plotH, line);

            // Time labels.
            long span = now - x0;
            int tickCount = 5;
            for (int i = 0; i <= tickCount; i++)
            {
                long t = x0 + span * i / tickCount;
                DateTime local = DateTimeOffset.FromUnixTimeMilliseconds(t).UtcDateTime;
                string label = span <= 2 * DayMs ? local.ToString("HH:mm") : local.ToString("d MMM");
                SKTextAlign align = i == 0 ? SKTextAlign.Left : i == tickCount ? SKTextAlign.Right : SKTextAlign.Center;
                text.Color = TextSecondary;
                canvas.DrawText(label, X(t), Height - 10, align, tickFont, text);
            }

            // Legend (always shown for 2+ players).
            if (series.Count >= 2)
            {
                float lx = Left;
                foreach (LpHistory s in series)
                {
                    SKColor color = SeriesSk(colorIndex(s.PlayerId));
                    using SKPaint dot = new() { IsAntialias = true, Color = color };
                    canvas.DrawCircle(lx + 5, 20, 5, dot);
                    text.Color = TextSecondary;
                    canvas.DrawText(s.Name, lx + 14, 24, SKTextAlign.Left, labelFont, text);
                    lx += 14 + labelFont.MeasureText(s.Name) + 18;
                }
            }

            // Step lines: LP only changes when a game ends, so hold each value until the next snapshot.
            List<(string Name, SKColor Color, float Y)> ends = [];
            foreach (LpHistory s in series)
            {
                SKColor color = SeriesSk(colorIndex(s.PlayerId));
                using SKPath path = new();
                path.MoveTo(X(s.Points[0].Timestamp), Y(s.Points[0].AbsoluteLp));
                foreach (LpPoint p in s.Points.Skip(1))
                {
                    path.LineTo(X(p.Timestamp), path.LastPoint.Y);
                    path.LineTo(X(p.Timestamp), Y(p.AbsoluteLp));
                }
                path.LineTo(X(now), path.LastPoint.Y);

                using SKPaint stroke = new()
                {
                    IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2, Color = color,
                    StrokeJoin = SKStrokeJoin.Round, StrokeCap = SKStrokeCap.Round
                };
                canvas.DrawPath(path, stroke);

                // Markers with a 2px surface ring so they stay legible where lines cross.
                using SKPaint fill = new() { IsAntialias = true, Color = color };
                using SKPaint ring = new() { IsAntialias = true, Color = Surface };
                foreach (LpPoint p in s.Points)
                {
                    canvas.DrawCircle(X(p.Timestamp), Y(p.AbsoluteLp), 6, ring);
                    canvas.DrawCircle(X(p.Timestamp), Y(p.AbsoluteLp), 4, fill);
                }
                ends.Add((s.Name.Split('#')[0], color, Y(s.Points[^1].AbsoluteLp)));
            }

            // End-of-line labels, nudged apart so they never overlap.
            if (directLabels)
            {
                ends.Sort((a, b) => a.Y.CompareTo(b.Y));
                for (int i = 1; i < ends.Count; i++)
                {
                    if (ends[i].Y < ends[i - 1].Y + 17) ends[i] = ends[i] with { Y = ends[i - 1].Y + 17 };
                }
                foreach ((string name, SKColor color, float y) in ends)
                {
                    using SKPaint dot = new() { IsAntialias = true, Color = color };
                    canvas.DrawCircle(Left + plotW + 12, y, 4, dot);
                    text.Color = TextPrimary;
                    canvas.DrawText(name, Left + plotW + 22, y + 4.5f, SKTextAlign.Left, labelFont, text);
                }
            }

            using SKImage image = surface.Snapshot();
            using SKData data = image.Encode(SKEncodedImageFormat.Png, 100);
            return data.ToArray();
        }

        private static SKColor SeriesSk(int index) => index >= 0 && index < Series.Length ? Series[index] : Overflow;

        /// <summary>Text rank for a point on the absolute LP scale, e.g. "Diamond IV · 30 LP".</summary>
        public static string RankLabel(int absoluteLp)
        {
            if (absoluteLp >= ApexBase) return $"Master+ · {absoluteLp - ApexBase} LP";
            return $"{Tiers[absoluteLp / 400]} {Divisions[absoluteLp % 400 / 100]} · {absoluteLp % 100} LP";
        }
    }
}
