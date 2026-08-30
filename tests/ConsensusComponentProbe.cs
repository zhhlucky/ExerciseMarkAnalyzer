using ExerciseMarkAnalyzer.Core;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;

internal static class ConsensusComponentProbe
{
    private const int BackgroundExpansionPixels = 6;

    private sealed class Component
    {
        public readonly List<Point> Pixels = new List<Point>();
        public int Left = Int32.MaxValue;
        public int Top = Int32.MaxValue;
        public int Right = -1;
        public int Bottom = -1;
    }

    public static int Main(string[] args)
    {
        if (args.Length == 0)
        {
            Console.Error.WriteLine(
                "Usage: ConsensusComponentProbe <image> [image ...]");
            return 2;
        }

        foreach (string input in args)
        {
            string path = Path.GetFullPath(input);
            using (var bitmap = LoadBitmapUnlocked(path))
            {
                RedMaskResult mask = RedMaskExtractor.Extract(bitmap);
                List<Component> components = Extract(mask);
                Console.WriteLine("image=" + path);
                foreach (Component component in components)
                {
                    int width = component.Right - component.Left + 1;
                    int height = component.Bottom - component.Top + 1;
                    double fill = component.Pixels.Count /
                                  (double)Math.Max(1, width * height);
                    double background = MeasureBackgroundInk(
                        bitmap,
                        mask,
                        component);
                    RedMarkKind mark = ClassifyComponent(component);
                    Console.WriteLine(
                        String.Format(
                            CultureInfo.InvariantCulture,
                            "area={0};bbox={1}x{2};fill={3:0.000};" +
                            "bg={4:0.000};mark={5};xy={6},{7}",
                            component.Pixels.Count,
                            width,
                            height,
                            fill,
                            background,
                            mark,
                            component.Left,
                            component.Top));
                }
            }
        }
        return 0;
    }

    private static List<Component> Extract(RedMaskResult mask)
    {
        int width = mask.Width;
        int height = mask.Height;
        var visited = new bool[checked(width * height)];
        var queue = new int[visited.Length];
        var result = new List<Component>();
        for (int start = 0; start < visited.Length; start++)
        {
            int startY = start / width;
            int startX = start - startY * width;
            if (visited[start] || !mask.IsRed(startX, startY))
                continue;

            int head = 0;
            int tail = 0;
            queue[tail++] = start;
            visited[start] = true;
            var component = new Component();
            while (head < tail)
            {
                int index = queue[head++];
                int y = index / width;
                int x = index - y * width;
                component.Pixels.Add(new Point(x, y));
                if (x < component.Left) component.Left = x;
                if (x > component.Right) component.Right = x;
                if (y < component.Top) component.Top = y;
                if (y > component.Bottom) component.Bottom = y;
                for (int offsetY = -1; offsetY <= 1; offsetY++)
                {
                    int neighbourY = y + offsetY;
                    if (neighbourY < 0 || neighbourY >= height)
                        continue;
                    for (int offsetX = -1; offsetX <= 1; offsetX++)
                    {
                        if (offsetX == 0 && offsetY == 0)
                            continue;
                        int neighbourX = x + offsetX;
                        if (neighbourX < 0 || neighbourX >= width)
                            continue;
                        int neighbour = neighbourY * width + neighbourX;
                        if (!visited[neighbour] &&
                            mask.IsRed(neighbourX, neighbourY))
                        {
                            visited[neighbour] = true;
                            queue[tail++] = neighbour;
                        }
                    }
                }
            }
            result.Add(component);
        }
        return result;
    }

    private static double MeasureBackgroundInk(
        Bitmap bitmap,
        RedMaskResult redMask,
        Component component)
    {
        int left = Math.Max(
            0,
            component.Left - BackgroundExpansionPixels);
        int top = Math.Max(
            0,
            component.Top - BackgroundExpansionPixels);
        int right = Math.Min(
            bitmap.Width - 1,
            component.Right + BackgroundExpansionPixels);
        int bottom = Math.Min(
            bitmap.Height - 1,
            component.Bottom + BackgroundExpansionPixels);
        int backgroundPixels = 0;
        int inkPixels = 0;
        for (int y = top; y <= bottom; y++)
        {
            for (int x = left; x <= right; x++)
            {
                if (redMask.IsRed(x, y))
                    continue;
                Color color = bitmap.GetPixel(x, y);
                int maximum = Math.Max(
                    color.R,
                    Math.Max(color.G, color.B));
                int minimum = Math.Min(
                    color.R,
                    Math.Min(color.G, color.B));
                if (minimum < 215 || maximum - minimum > 25)
                    inkPixels++;
                backgroundPixels++;
            }
        }
        return inkPixels / (double)Math.Max(1, backgroundPixels);
    }

    private static RedMarkKind ClassifyComponent(Component component)
    {
        int width = component.Right - component.Left + 1;
        int height = component.Bottom - component.Top + 1;
        using (var bitmap = new Bitmap(width, height))
        using (Graphics graphics = Graphics.FromImage(bitmap))
        {
            graphics.Clear(Color.White);
            foreach (Point point in component.Pixels)
            {
                bitmap.SetPixel(
                    point.X - component.Left,
                    point.Y - component.Top,
                    Color.FromArgb(224, 28, 36));
            }
            return MarkClassifier.Classify(
                bitmap,
                new NormalizedRectangle(0, 0, 1, 1)).MarkKind;
        }
    }

    private static Bitmap LoadBitmapUnlocked(string path)
    {
        using (var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete))
        using (Image source = Image.FromStream(stream, true, true))
        {
            return new Bitmap(source);
        }
    }
}
