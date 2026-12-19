using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

// Карта сверху вокруг Akvin: то, что она «видит» вокруг себя (север сверху)
class MapView : Control
{
    int r = 16;
    string[] rows = Array.Empty<string>();
    IBrush[] pal = Array.Empty<IBrush>();
    List<(int dx, int dz, char k)> ents = new();
    double yaw;

    public void Set(int radius, double yawRad, string[] colors, string[] mapRows, List<(int, int, char)> entities)
    {
        r = radius; yaw = yawRad; rows = mapRows; ents = entities;
        pal = colors.Select(c => (IBrush)new SolidColorBrush(Color.Parse(c))).ToArray();
        InvalidateVisual();
    }

    public void Clear() { rows = Array.Empty<string>(); ents = new(); InvalidateVisual(); }

    public override void Render(DrawingContext c)
    {
        double W = Bounds.Width, H = Bounds.Height;
        c.DrawRectangle(new SolidColorBrush(Color.Parse("#1d1d1b")), null, new Rect(0, 0, W, H));
        if (rows.Length == 0)
        {
            var ft = new FormattedText("Карта появится, когда Akvin зайдёт в игру", System.Globalization.CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight, Typeface.Default, 13, Brushes.Gray) { MaxTextWidth = W - 20 };
            c.DrawText(ft, new Point(10, 10));
            return;
        }

        int n = 2 * r + 1;
        double cell = Math.Min(W, H) / n;
        for (int z = 0; z < rows.Length && z < n; z++)
        {
            var row = rows[z];
            for (int x = 0; x < row.Length && x < n; x++)
            {
                char ch = row[x];
                int i = ch <= '9' ? ch - '0' : ch - 'a' + 10;   // индекс цвета (система по основанию 36)
                if (i < pal.Length)
                    c.DrawRectangle(pal[i], null, new Rect(x * cell, z * cell, cell + 0.5, cell + 0.5));
            }
        }

        foreach (var (dx, dz, k) in ents)
        {
            string col = k == 'h' ? "#ff3b30" : k == 'p' ? "#ffffff" : k == 'i' ? "#ffd84d" : "#34c759";
            c.DrawEllipse(new SolidColorBrush(Color.Parse(col)), new Pen(Brushes.Black, 1),
                new Point((dx + r + 0.5) * cell, (dz + r + 0.5) * cell), cell * 0.45, cell * 0.45);
        }

        // Akvin в центре и стрелка направления взгляда (yaw 0 = на север)
        var center = new Point((r + 0.5) * cell, (r + 0.5) * cell);
        c.DrawEllipse(new SolidColorBrush(Color.Parse("#2b6fd6")), new Pen(Brushes.White, 2), center, cell * 0.6, cell * 0.6);
        var tip = new Point(center.X - Math.Sin(yaw) * cell * 3, center.Y - Math.Cos(yaw) * cell * 3);
        c.DrawLine(new Pen(Brushes.White, 2), center, tip);
    }
}
