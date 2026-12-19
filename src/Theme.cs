using System;
using System.Drawing;
using System.Windows.Forms;

namespace AdgConsole
{
    internal static class Theme
    {
        public static double Scale = 1.0;

        public static readonly Color Text = Color.FromArgb(17, 24, 39);
        public static readonly Color Sub = Color.FromArgb(107, 114, 128);
        public static readonly Color Green = Color.FromArgb(22, 163, 74);
        public static readonly Color Red = Color.FromArgb(220, 38, 38);
        public static readonly Color Amber = Color.FromArgb(217, 119, 6);
        public static readonly Color AmberHover = Color.FromArgb(180, 83, 9);
        public static readonly Color Card = Color.FromArgb(247, 248, 250);
        public static readonly Color Border = Color.FromArgb(226, 229, 234);
        public static readonly Color Hover = Color.FromArgb(243, 244, 246);

        public static Font Title;
        public static Font State;
        public static Font Bold;
        public static Font Body;
        public static Font Link;
        public static Font Small;
        public static Font Note;

        public static void Init(double scale)
        {
            Scale = scale;
            Title = new Font("Microsoft YaHei UI", 15f, FontStyle.Bold);
            State = new Font("Microsoft YaHei UI", 14f, FontStyle.Bold);
            Bold = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
            Body = new Font("Microsoft YaHei UI", 9f);
            Link = new Font("Microsoft YaHei UI", 9f, FontStyle.Underline);
            Small = new Font("Microsoft YaHei UI", 8.5f);
            Note = new Font("Microsoft YaHei UI", 8f);
        }

        public static int S(double v)
        {
            return (int)Math.Round(v * Scale);
        }

        public static Label MakeLabel(string text, double x, double y, double w, double h,
            Font font, Color color, Control parent)
        {
            Label l = new Label();
            l.Text = text;
            l.Location = new Point(S(x), S(y));
            l.Size = new Size(S(w), S(h));
            l.Font = font;
            l.ForeColor = color;
            l.BackColor = parent != null ? parent.BackColor : Color.White;
            l.AutoSize = false;
            l.TextAlign = ContentAlignment.MiddleLeft;
            l.UseCompatibleTextRendering = false;
            l.Margin = Padding.Empty;
            if (parent != null) parent.Controls.Add(l);
            return l;
        }

        public static Panel MakeCard(double x, double y, double w, double h, Control parent)
        {
            Panel p = new Panel();
            p.Location = new Point(S(x), S(y));
            p.Size = new Size(S(w), S(h));
            p.BackColor = Card;
            p.Margin = Padding.Empty;
            parent.Controls.Add(p);
            return p;
        }

        public static Button MakeButton(string text, double x, double y, double w, double h,
            Color fore, Color border, Control parent)
        {
            Button b = new Button();
            b.Text = text;
            b.Location = new Point(S(x), S(y));
            b.Size = new Size(S(w), S(h));
            b.FlatStyle = FlatStyle.Flat;
            b.Font = Body;
            b.Cursor = Cursors.Hand;
            b.BackColor = Color.White;
            b.ForeColor = fore;
            b.UseVisualStyleBackColor = false;
            b.FlatAppearance.BorderSize = 1;
            b.FlatAppearance.BorderColor = border;
            b.FlatAppearance.MouseOverBackColor = Hover;
            b.FlatAppearance.MouseDownBackColor = Color.FromArgb(229, 231, 235);
            b.TabStop = false;
            b.Margin = Padding.Empty;
            if (parent != null) parent.Controls.Add(b);
            return b;
        }
    }

}
