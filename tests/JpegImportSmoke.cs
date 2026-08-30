using ExerciseMarkAnalyzer.Core;
using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;

internal static class JpegImportSmoke
{
    public static int Main(string[] args)
    {
        if (args.Length != 2)
        {
            Console.Error.WriteLine(
                "Usage: JpegImportSmoke <source-jpeg> <test-root>");
            return 2;
        }

        var sourcePath = Path.GetFullPath(args[0]);
        var testRoot = Path.GetFullPath(args[1]);
        if (!File.Exists(sourcePath))
        {
            Console.Error.WriteLine("Source JPEG was not found.");
            return 3;
        }

        var inputDirectory = Path.Combine(testRoot, "input");
        var cacheDirectory = Path.Combine(testRoot, "cache");
        Directory.CreateDirectory(inputDirectory);
        Directory.CreateDirectory(cacheDirectory);

        var upperPath = Path.Combine(inputDirectory, "学生甲.JPEG");
        var lowerPath = Path.Combine(inputDirectory, "学生乙.jpeg");
        File.Copy(sourcePath, upperPath, true);
        File.Copy(sourcePath, lowerPath, true);
        File.WriteAllText(
            Path.Combine(inputDirectory, "忽略我.txt"),
            "not an image");

        var pages = DocumentImporter.ImportAsync(
                new[] { inputDirectory },
                cacheDirectory,
                null,
                CancellationToken.None)
            .GetAwaiter()
            .GetResult();

        if (pages.Count != 2)
        {
            Console.Error.WriteLine(
                "Expected 2 JPEG pages, found " + pages.Count + ".");
            return 4;
        }

        var extensions = pages
            .Select(page => Path.GetExtension(page.SourcePath))
            .OrderBy(value => value, StringComparer.Ordinal)
            .ToArray();
        if (!extensions.Any(value =>
                string.Equals(
                    value,
                    ".jpeg",
                    StringComparison.OrdinalIgnoreCase)) ||
            pages.Any(page =>
                page.PixelWidth <= 0 ||
                page.PixelHeight <= 0 ||
                !File.Exists(page.ImagePath)))
        {
            Console.Error.WriteLine(
                "JPEG extension or decoded dimensions were invalid.");
            return 5;
        }

        foreach (var page in pages)
        {
            using (var image = Image.FromFile(page.ImagePath, false))
            {
                if (image.Width != page.PixelWidth ||
                    image.Height != page.PixelHeight)
                {
                    Console.Error.WriteLine(
                        "Decoded JPEG dimensions did not match importer metadata.");
                    return 6;
                }
            }
        }

        Console.WriteLine(
            "jpeg-import=PASS; files=2; " +
            "extensions=.JPEG,.jpeg; decoded=2; folder-scan=yes");
        return 0;
    }
}
