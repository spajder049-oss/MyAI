using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using System.Globalization;

// Визуализация жизни: сцена, человечки, дом, показатели и график
class LifeView : Control
{
    public Life? L;
    public int Action;
    public string Caption = "";
    public readonly List<double> Hist = new();

    static readonly string[] HAct = { "", "Работает", "Учится", "Строит бизнес", "Растит семью", "Копит и инвестирует", "Отдыхает" };
    static readonly string[] FAct = { "", "Ищет еду", "Отдыхает", "Ищет пару", "Откладывает яйца", "Прячется" };

    public void Push(double v) { Hist.Add(v); InvalidateVisual(); }

    static SolidColorBrush Br(string hex, double op = 1) => new(Color.Parse(hex), op);
    static Color Lerp(Color a, Color b, double t) =>
        Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    static void Txt(DrawingContext c, string s, double x, double y, double size = 14, string col = "#1d1d1b", double maxW = 10000, bool bold = false)
    {
        var ft = new FormattedText(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(FontFamily.Default, FontStyle.Normal, bold ? FontWeight.Bold : FontWeight.Normal), size, Br(col))
        { MaxTextWidth = maxW };
        c.DrawText(ft, new Point(x, y));
    }

    static void Bar(DrawingContext c, double x, double y, double w, double frac, string col, string label)
    {
        frac = Math.Clamp(frac, 0, 1);
        c.DrawRectangle(Br("#dddddd"), null, new Rect(x + 78, y + 3, w, 10));
        c.DrawRectangle(Br(col), null, new Rect(x + 78, y + 3, w * frac, 10));
        Txt(c, label, x, y, 12);
    }

    static void Person(DrawingContext c, double cx, double gy, double h, string col, bool old)
    {
        var pen = new Pen(Br(col), Math.Max(2, h / 22));
        double head = h * 0.14, bodyBot = gy - h * 0.34;
        c.DrawEllipse(Br(old ? "#d9d9d9" : "#f1c9a0"), pen, new Point(cx, gy - h + head), head, head);
        c.DrawLine(pen, new Point(cx, gy - h + head * 2), new Point(cx, bodyBot));
        c.DrawLine(pen, new Point(cx - h * 0.22, gy - h * 0.62), new Point(cx + h * 0.22, gy - h * 0.62));
        c.DrawLine(pen, new Point(cx, bodyBot), new Point(cx - h * 0.15, gy));
        c.DrawLine(pen, new Point(cx, bodyBot), new Point(cx + h * 0.15, gy));
    }

    public override void Render(DrawingContext c)
    {
        double W = Bounds.Width, H = Bounds.Height;
        if (W < 120 || H < 120) return;
        var l = L;
        if (l == null)
        {
            c.DrawRectangle(Br("#8fd3ff"), null, new Rect(0, 0, W, H));
            Txt(c, "Здесь будет жизнь Akvin. Нажмите «Начать жизнь».", 20, 20, 18);
            return;
        }

        if (l.Fly) DrawFly(c, l, W, H); else DrawHuman(c, l, W, H);
        DrawHud(c, l);
        DrawChart(c, l, W, H);

        if (Caption.Length > 0)
        {
            double cw = Math.Max(100, W - 290);
            c.DrawRectangle(Br("#ffffff", 0.82), new Pen(Br("#999999"), 1), new Rect(280, 10, cw, 46), 8, 8);
            Txt(c, Caption, 288, 14, 13, "#1d1d1b", cw - 16);
        }

        if (!l.Alive)
        {
            c.DrawRectangle(new SolidColorBrush(Colors.Black, 0.55), null, new Rect(0, 0, W, H));
            Txt(c, l.Fly ? $"{l.Name} прожила {l.Age} дней" : $"{l.Name} прожил(а) {l.Age} лет", 30, H * 0.35, 28, "#ffffff", W - 60, true);
            Txt(c, l.Stats(), 30, H * 0.35 + 44, 15, "#e6e6e6", W - 60);
        }
    }

    void DrawHuman(DrawingContext c, Life l, double W, double H)
    {
        double t = Math.Min(1, l.Age / 90.0);
        c.DrawRectangle(new SolidColorBrush(Lerp(Color.Parse("#8fd3ff"), Color.Parse("#f0a37a"), t)), null, new Rect(0, 0, W, H));
        double gy = H * 0.68;
        double sx = W * (0.08 + 0.84 * t), sy = H * 0.34 - Math.Sin(Math.PI * t) * H * 0.22;
        c.DrawEllipse(Br("#ffe066"), null, new Point(sx, sy), 22, 22);
        c.DrawRectangle(Br("#5aa05a"), null, new Rect(0, gy, W, H - gy));

        double hw = Math.Min(190, W * 0.3), hh = Math.Min(130, H * 0.28), hx = W - hw - 30;
        if (l.House)
        {
            c.DrawRectangle(Br("#e8c99b"), new Pen(Br("#7a5c36"), 2), new Rect(hx, gy - hh, hw, hh));
            var roof = new StreamGeometry();
            using (var g = roof.Open())
            {
                g.BeginFigure(new Point(hx - 12, gy - hh), true);
                g.LineTo(new Point(hx + hw / 2, gy - hh - hh * 0.45));
                g.LineTo(new Point(hx + hw + 12, gy - hh));
                g.EndFigure(true);
            }
            c.DrawGeometry(Br("#b5523b"), null, roof);
            c.DrawRectangle(Br("#7a5c36"), null, new Rect(hx + hw * 0.4, gy - hh * 0.55, hw * 0.2, hh * 0.55));
            c.DrawRectangle(Br("#bfe3ff"), new Pen(Br("#7a5c36"), 2), new Rect(hx + hw * 0.1, gy - hh * 0.75, hw * 0.2, hh * 0.25));
        }
        else
        {
            c.DrawRectangle(Br("#c9c9c9"), new Pen(Br("#777777"), 2), new Rect(hx + hw * 0.25, gy - hh * 0.4, hw * 0.5, hh * 0.4));
            Txt(c, "съёмная комната", hx + hw * 0.15, gy + 6, 12);
        }

        double px = 50;
        double ph = 40 + 70 * Math.Min(1, l.Age / 18.0);
        if (l.Age > 70) ph *= 0.93;
        Person(c, px, gy, ph, "#2b4c9b", l.Age > 60);
        if (l.Married) Person(c, px + 55, gy, 100, "#b03a7a", l.Age > 60);
        for (int i = 0; i < Math.Min(4, l.Kids.Count); i++)
            Person(c, px + 110 + i * 34, gy, 30 + 70 * Math.Min(1, l.Kids[i] / 18.0), "#6b4c9b", false);

        if (l.Grandkids > 0)
        {
            for (int i = 0; i < Math.Min(8, l.Grandkids); i++)
                Person(c, 40 + i * 24, gy + 60, 28, "#c4762a", false);
            Txt(c, $"внуки: {l.Grandkids}", 40, gy + 66, 12);
        }
    }

    void DrawFly(DrawingContext c, Life l, double W, double H)
    {
        c.DrawRectangle(Br("#cfe9a8"), null, new Rect(0, 0, W, H));
        c.DrawRectangle(Br("#7fbf6a"), null, new Rect(0, H * 0.8, W, H * 0.2));

        int fl = 3 + l.Energy / 20;
        for (int i = 0; i < fl; i++)
        {
            double fx = W * (0.08 + 0.7 * ((i * 0.37) % 1)), fy = H * (0.58 + 0.15 * ((i * 0.61) % 1));
            c.DrawLine(new Pen(Br("#3d8f3d"), 3), new Point(fx, fy), new Point(fx, H * 0.82));
            c.DrawEllipse(Br("#ff7ab8"), null, new Point(fx, fy), 11, 11);
            c.DrawEllipse(Br("#ffd84d"), null, new Point(fx, fy), 4, 4);
        }

        // паутина в углу
        var wp = new Pen(Br("#ffffff", 0.9), 1.5);
        double wx = W - 6, wy = 6;
        for (int k = 0; k < 5; k++)
        {
            double a = Math.PI / 2 + k * Math.PI / 8;
            c.DrawLine(wp, new Point(wx, wy), new Point(wx + Math.Cos(a) * 130, wy + Math.Sin(a) * 130));
        }
        for (int r = 1; r <= 3; r++)
            for (int k = 0; k < 4; k++)
            {
                double a1 = Math.PI / 2 + k * Math.PI / 8, a2 = a1 + Math.PI / 8;
                c.DrawLine(wp, new Point(wx + Math.Cos(a1) * 40 * r, wy + Math.Sin(a1) * 40 * r),
                               new Point(wx + Math.Cos(a2) * 40 * r, wy + Math.Sin(a2) * 40 * r));
            }
        c.DrawEllipse(Br("#222222"), null, new Point(W - 70, 70), 9, 7);

        double x = W * 0.5 + Math.Sin(l.Age * 0.9) * W * 0.25, y = H * 0.4 + Math.Cos(l.Age * 1.3) * H * 0.13;
        bool flap = l.Age % 2 == 0;
        if (l.Mate) FlyShape(c, x - 60, y + 26, 0.8, !flap);
        FlyShape(c, x, y, 1.0, flap);
        if (Action == 5)
            c.DrawEllipse(Br("#3d9f4d", 0.95), new Pen(Br("#2b7a39"), 2), new Point(x, y - 4), 40, 22);
        if (l.Alive && Action >= 1 && Action < FAct.Length)
            Txt(c, FAct[Action], x + 22, y - 40, 13);

        int eggs = Math.Min(180, l.Eggs / 2);
        for (int i = 0; i < eggs; i++)
            c.DrawEllipse(Br("#fff4c2"), new Pen(Br("#c8b45a"), 1), new Point(16 + (i % 30) * 10, H - 16 - (i / 30) * 10), 3.5, 3.5);
        if (l.Eggs > 0) Txt(c, "яйца", 16, H - 16 - ((eggs - 1) / 30) * 10 - 26, 12);
    }

    static void FlyShape(DrawingContext c, double x, double y, double s, bool flap)
    {
        var wing = Br("#ffffff", 0.7);
        var wp = new Pen(Br("#8899aa"), 1);
        double a = flap ? 0.9 : 0.35;
        using (c.PushTransform(Matrix.CreateRotation(-a) * Matrix.CreateTranslation(x, y)))
            c.DrawEllipse(wing, wp, new Point(0, -14 * s), 6 * s, 15 * s);
        using (c.PushTransform(Matrix.CreateRotation(a) * Matrix.CreateTranslation(x, y)))
            c.DrawEllipse(wing, wp, new Point(0, -14 * s), 6 * s, 15 * s);
        c.DrawEllipse(Br("#333333"), null, new Point(x, y), 16 * s, 9 * s);
        c.DrawEllipse(Br("#222222"), null, new Point(x + 17 * s, y - 2 * s), 8 * s, 7 * s);
        c.DrawEllipse(Br("#dd3333"), null, new Point(x + 20 * s, y - 4 * s), 3 * s, 3 * s);
    }

    void DrawHud(DrawingContext c, Life l)
    {
        c.DrawRectangle(Br("#ffffff", 0.78), new Pen(Br("#999999"), 1), new Rect(10, 10, 258, l.Fly ? 100 : 138), 8, 8);
        if (l.Fly)
        {
            Txt(c, $"{l.Name}, день {l.Age}", 20, 16, 15, "#1d1d1b", 240, true);
            Txt(c, "Сейчас: " + (l.Alive && Action >= 1 && Action < FAct.Length ? FAct[Action] : "-"), 20, 38, 13);
            Txt(c, $"Пара: {(l.Mate ? "есть" : "нет")}   Яиц: {l.Eggs}", 20, 56, 13);
            Bar(c, 20, 78, 150, l.Energy / 100.0, "#e0892b", "Энергия");
        }
        else
        {
            string act = l.Age < 18 ? "Растёт и учится в школе" : l.Age >= 65 ? "На пенсии" : (Action >= 1 && Action < HAct.Length ? HAct[Action] : "-");
            Txt(c, $"{l.Name}, возраст {l.Age}", 20, 16, 15, "#1d1d1b", 240, true);
            Txt(c, "Сейчас: " + act, 20, 38, 13, "#1d1d1b", 240);
            Txt(c, $"Деньги: {l.Money:N0}", 20, 56, 13);
            Bar(c, 20, 80, 150, l.Health / 100.0, "#d9534f", "Здоровье");
            Bar(c, 20, 98, 150, l.Happy / 100.0, "#e8b923", "Счастье");
            Bar(c, 20, 116, 150, l.Edu / 5.0, "#3b78d8", "Образование");
        }
    }

    void DrawChart(DrawingContext c, Life l, double W, double H)
    {
        if (Hist.Count < 2) return;
        var r = new Rect(W - 250, H - 112, 240, 102);
        c.DrawRectangle(Br("#ffffff", 0.78), new Pen(Br("#999999"), 1), r, 6, 6);
        Txt(c, l.Fly ? "Энергия по дням" : "Деньги по годам", r.X + 6, r.Y + 3, 11);
        double mn = Hist.Min(), mx = Hist.Max();
        if (mx - mn < 1) mx = mn + 1;
        Point P(int i) => new(r.X + 8 + (r.Width - 16) * i / Math.Max(1, Hist.Count - 1),
                              r.Bottom - 8 - (r.Height - 30) * (Hist[i] - mn) / (mx - mn));
        if (mn < 0 && mx > 0)
        {
            double zy = r.Bottom - 8 - (r.Height - 30) * (0 - mn) / (mx - mn);
            c.DrawLine(new Pen(Br("#aaaaaa"), 1), new Point(r.X + 8, zy), new Point(r.Right - 8, zy));
        }
        var pen = new Pen(Br("#2b6fd6"), 2);
        for (int i = 1; i < Hist.Count; i++) c.DrawLine(pen, P(i - 1), P(i));
    }
}
