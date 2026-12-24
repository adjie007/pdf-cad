using System.Drawing;
using System.Windows.Forms;

namespace PdfCad
{
    // Warna dan pembuat kontrol datar yang dipakai jendela utama.
    internal static class Theme
    {
        public static readonly Color Navy = Color.FromArgb(20, 50, 79);
        public static readonly Color Orange = Color.FromArgb(255, 138, 31);
        public static readonly Color Ink = Color.FromArgb(31, 41, 55);
        public static readonly Color Muted = Color.FromArgb(107, 114, 128);
        public static readonly Color Line = Color.FromArgb(226, 232, 240);
        public static readonly Color Canvas = Color.FromArgb(241, 245, 249);

        public static Button Button(string text, Color back, Color fore)
        {
            var button = new Button
            {
                Text = text, BackColor = back, ForeColor = fore, FlatStyle = FlatStyle.Flat,
                Height = 38, Cursor = Cursors.Hand, UseVisualStyleBackColor = false
            };
            button.FlatAppearance.BorderSize = back == Color.White ? 1 : 0;
            button.FlatAppearance.BorderColor = Line;
            return button;
        }

        // Pilihan bersegmen: radio berbentuk tombol, yang terpilih berwarna navy.
        public static RadioButton Segment(string text, bool selected)
        {
            var radio = new RadioButton
            {
                Text = text, Appearance = Appearance.Button, FlatStyle = FlatStyle.Flat,
                TextAlign = ContentAlignment.MiddleCenter, Height = 34, Cursor = Cursors.Hand
            };
            radio.FlatAppearance.BorderColor = Line;
            radio.FlatAppearance.CheckedBackColor = Navy;
            radio.CheckedChanged += (s, e) => radio.ForeColor = radio.Checked ? Color.White : Ink;
            radio.BackColor = Color.White;
            radio.ForeColor = Ink;
            radio.Checked = selected;
            return radio;
        }

        public static Label Caption(string text)
        {
            return new Label
            {
                Text = text.ToUpperInvariant(), ForeColor = Muted, AutoSize = true,
                Font = new Font("Segoe UI Semibold", 8f), Margin = new Padding(0, 18, 0, 6)
            };
        }
    }
}
