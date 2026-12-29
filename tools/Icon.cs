using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

class IconBuilder
{
    static void Tile(Graphics g, int x, int y, int side, int r, string color)
    {
        using (var path = new GraphicsPath())
        using (var brush = new SolidBrush(ColorTranslator.FromHtml(color)))
        {
            int d = r * 2, right = x + side - d, bottom = y + side - d;
            path.AddArc(x, y, d, d, 180, 90);
            path.AddArc(right, y, d, d, 270, 90);
            path.AddArc(right, bottom, d, d, 0, 90);
            path.AddArc(x, bottom, d, d, 90, 90);
            path.CloseFigure();
            g.FillPath(brush, path);
        }
    }

    static void Main(string[] args)
    {
        int[] sizes = {16, 20, 24, 32, 40, 48, 64, 128, 256};
        using (var file = new BinaryWriter(File.Create(args[0])))
        {
            file.Write((short)0);
            file.Write((short)1);
            file.Write((short)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            foreach (int size in sizes)
            using (var buffer = new MemoryStream())
            using (var bmp = new Bitmap(size, size))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.ScaleTransform(size / 256f, size / 256f);
                Tile(g, 0, 0, 256, 60, "#222C46");
                Tile(g, 33, 43, 81, 20, "#B5C8FF");
                Tile(g, 33, 145, 81, 20, "#829EF6");
                Tile(g, 135, 145, 81, 20, "#ADC2FF");
                g.TranslateTransform(185, 71);
                g.RotateTransform(13);
                Tile(g, -42, -42, 84, 20, "#79F3DB");
                bmp.Save(buffer, ImageFormat.Png);
                file.Write((byte)size);
                file.Write((byte)size);
                file.Write((short)0);
                file.Write((short)1);
                file.Write((short)32);
                file.Write((int)buffer.Length);
                file.Write(offset);
                long next = file.BaseStream.Position;
                file.BaseStream.Position = offset;
                file.Write(buffer.ToArray());
                offset += (int)buffer.Length;
                file.BaseStream.Position = next;
            }
        }
    }
}
