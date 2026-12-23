using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

internal static class GenerateIcon
{
    private static void Main(string[] args)
    {
        int[] sizes = { 16, 32, 48, 256 };
        byte[][] images = new byte[sizes.Length][];
        for (int i = 0; i < sizes.Length; i++)
            images[i] = Render(sizes[i]);

        using (BinaryWriter output = new BinaryWriter(File.Create(args[0])))
        {
            output.Write((ushort)0);
            output.Write((ushort)1);
            output.Write((ushort)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                output.Write((byte)(sizes[i] % 256));
                output.Write((byte)(sizes[i] % 256));
                output.Write((ushort)0);
                output.Write((ushort)1);
                output.Write((ushort)32);
                output.Write(images[i].Length);
                output.Write(offset);
                offset += images[i].Length;
            }
            foreach (byte[] image in images)
                output.Write(image);
        }
    }

    private static byte[] Render(int size)
    {
        using (Bitmap bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb))
        using (Graphics graphics = Graphics.FromImage(bitmap))
        using (GraphicsPath shield = new GraphicsPath())
        using (SolidBrush shadow = new SolidBrush(Color.FromArgb(120, 13, 34, 95)))
        using (SolidBrush rim = new SolidBrush(Color.FromArgb(29, 65, 171)))
        using (SolidBrush blue = new SolidBrush(Color.FromArgb(46, 91, 216)))
        using (SolidBrush white = new SolidBrush(Color.FromArgb(243, 248, 255)))
        using (SolidBrush knob = new SolidBrush(Color.FromArgb(29, 65, 171)))
        using (MemoryStream png = new MemoryStream())
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.ScaleTransform(size / 256F, size / 256F);
            shield.StartFigure();
            shield.AddBezier(128, 12, 158, 29, 186, 37, 221, 44);
            shield.AddLine(221, 44, 221, 107);
            shield.AddBezier(221, 107, 221, 175, 186, 217, 128, 244);
            shield.AddBezier(128, 244, 70, 217, 35, 175, 35, 107);
            shield.AddLine(35, 107, 35, 44);
            shield.AddBezier(35, 44, 70, 37, 98, 29, 128, 12);
            shield.CloseFigure();

            graphics.TranslateTransform(0, 5);
            graphics.FillPath(shadow, shield);
            graphics.TranslateTransform(0, -5);
            graphics.FillPath(rim, shield);
            graphics.TranslateTransform(128, 125);
            graphics.ScaleTransform(0.87F, 0.87F);
            graphics.TranslateTransform(-128, -125);
            graphics.FillPath(blue, shield);
            graphics.ResetTransform();
            graphics.ScaleTransform(size / 256F, size / 256F);

            // 白色轨道和蓝色滑块组成开关。
            graphics.FillRectangle(white, 99, 96, 58, 58);
            graphics.FillEllipse(white, 70, 96, 58, 58);
            graphics.FillEllipse(white, 128, 96, 58, 58);
            graphics.FillEllipse(knob, 133, 101, 48, 48);

            bitmap.Save(png, ImageFormat.Png);
            return png.ToArray();
        }
    }
}
