using ExerciseMarkAnalyzer.Core;
using System;
using System.Drawing;

internal static class DetectorSmoke
{
    public static int Main(string[] args)
    {
        if (args.Length == 0)
            return 2;
        using (var image = new Bitmap(args[0]))
        {
            var result = QuestionDetector.DetectDetailed(image);
            Console.WriteLine(
                "regions={0}; columns={1}; confidence={2:0.000}",
                result.Regions.Count,
                result.ColumnCount,
                result.Confidence);
            for (var index = 0; index < result.Regions.Count; index++)
            {
                var region = result.Regions[index];
                Console.WriteLine(
                    "{0}: x={1:0.000} y={2:0.000} w={3:0.000} h={4:0.000}",
                    index + 1,
                    region.X,
                    region.Y,
                    region.Width,
                    region.Height);
            }
            return result.Regions.Count >= 8 && result.Regions.Count <= 10
                ? 0
                : 1;
        }
    }
}
