using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

internal static class GenerateSyntheticData
{
    private const int Width = 900;
    private const int Height = 1200;
    private const int QuestionCount = 8;

    public static int Main(string[] args)
    {
        var root = args.Length > 0
            ? Path.GetFullPath(args[0])
            : Path.Combine(Environment.CurrentDirectory, "SyntheticData");
        Directory.CreateDirectory(root);
        var students = Path.Combine(root, "students");
        Directory.CreateDirectory(students);

        using (var template = CreateTemplate())
        {
            template.Save(
                Path.Combine(root, "标准练习.png"),
                ImageFormat.Png);
            var names = new[] { "张三", "李四", "王五", "赵六", "陈七", "周八" };
            for (var student = 0; student < names.Length; student++)
            {
                using (var marked = new Bitmap(template))
                {
                    DrawMarks(marked, student);
                    using (var photographed = Photograph(marked, student))
                    {
                        photographed.Save(
                            Path.Combine(students, names[student] + ".jpg"),
                            ImageFormat.Jpeg);
                    }
                }
            }
        }
        Console.WriteLine(root);
        return 0;
    }

    private static Bitmap CreateTemplate()
    {
        var bitmap = new Bitmap(
            Width,
            Height,
            PixelFormat.Format24bppRgb);
        using (var graphics = Graphics.FromImage(bitmap))
        using (var titleFont = new Font("Microsoft YaHei", 25, FontStyle.Bold))
        using (var questionFont = new Font("Microsoft YaHei", 18))
        using (var thinPen = new Pen(Color.FromArgb(70, 70, 70), 2))
        {
            graphics.Clear(Color.White);
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.DrawRectangle(
                new Pen(Color.FromArgb(190, 190, 190), 2),
                18,
                18,
                Width - 36,
                Height - 36);
            graphics.DrawString(
                "六年级数学练习 · 合成验收样张",
                titleFont,
                Brushes.Black,
                175,
                42);
            graphics.DrawString(
                "姓名：____________   班级：________",
                questionFont,
                Brushes.Black,
                65,
                95);

            for (var question = 0; question < QuestionCount; question++)
            {
                var y = 175 + question * 120;
                graphics.DrawString(
                    (question + 1) + ". 计算并填写答案：",
                    questionFont,
                    Brushes.Black,
                    65,
                    y);
                graphics.DrawLine(thinPen, 300, y + 28, 800, y + 28);
                graphics.DrawString(
                    "答：________________________________",
                    questionFont,
                    Brushes.Black,
                    105,
                    y + 45);
            }
        }
        return bitmap;
    }

    private static void DrawMarks(Bitmap bitmap, int student)
    {
        using (var graphics = Graphics.FromImage(bitmap))
        using (var pen = new Pen(Color.FromArgb(225, 28, 45), 10))
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            pen.StartCap = LineCap.Round;
            pen.EndCap = LineCap.Round;
            for (var question = 0; question < QuestionCount; question++)
            {
                var y = 175 + question * 120;
                var mode = (student + question * 2) % 7;
                if (mode <= 2)
                {
                    DrawTick(graphics, pen, 720, y + 55);
                }
                else if (mode == 3)
                {
                    DrawCross(graphics, pen, 735, y + 48);
                }
                else if (mode == 4)
                {
                    graphics.DrawEllipse(pen, 690, y + 8, 100, 70);
                }
                else if (mode == 5)
                {
                    graphics.DrawLine(pen, 700, y + 25, 735, y + 60);
                }
                // mode 6 intentionally has no red mark and is therefore correct.
            }
        }
    }

    private static void DrawTick(
        Graphics graphics,
        Pen pen,
        int x,
        int y)
    {
        graphics.DrawLine(pen, x - 35, y - 3, x - 8, y + 24);
        graphics.DrawLine(pen, x - 8, y + 24, x + 52, y - 38);
    }

    private static void DrawCross(
        Graphics graphics,
        Pen pen,
        int x,
        int y)
    {
        graphics.DrawLine(pen, x - 40, y - 35, x + 40, y + 35);
        graphics.DrawLine(pen, x + 40, y - 35, x - 40, y + 35);
    }

    private static Bitmap Photograph(Bitmap page, int variant)
    {
        if (variant == 5)
        {
            var rotated = new Bitmap(Height, Width, PixelFormat.Format24bppRgb);
            using (var graphics = Graphics.FromImage(rotated))
            {
                graphics.Clear(Color.FromArgb(218, 216, 210));
                graphics.TranslateTransform(rotated.Width / 2f, rotated.Height / 2f);
                graphics.RotateTransform(90);
                graphics.DrawImage(
                    page,
                    -page.Width / 2f,
                    -page.Height / 2f,
                    page.Width,
                    page.Height);
            }
            return rotated;
        }

        var photo = new Bitmap(1030, 1370, PixelFormat.Format24bppRgb);
        using (var graphics = Graphics.FromImage(photo))
        {
            graphics.Clear(Color.FromArgb(205, 203, 198));
            graphics.SmoothingMode = SmoothingMode.HighQuality;
            var offset = variant * 3;
            var destination = new[]
            {
                new Point(65 + offset, 72 + variant),
                new Point(950 - variant, 58 + offset),
                new Point(78 - variant, 1305 - offset)
            };
            graphics.DrawImage(
                page,
                destination,
                new Rectangle(0, 0, page.Width, page.Height),
                GraphicsUnit.Pixel);
        }
        return photo;
    }
}
