using ExerciseMarkAnalyzer.Core;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

internal static class ImagePipelineSmoke
{
    private sealed class PageProbe
    {
        public string FileName;
        public int Rotation;
        public double Confidence;
        public int QuestionCount;
        public int CorrectCount;
        public int IncorrectCount;
        public long ElapsedMilliseconds;
        public string Error;
    }

    public static int Main(string[] args)
    {
        if (args.Length < 2)
        {
            Console.Error.WriteLine(
                "Usage: ImagePipelineSmoke <template.png> <students-directory> [iterations]");
            return 2;
        }

        string templatePath = Path.GetFullPath(args[0]);
        string studentDirectory = Path.GetFullPath(args[1]);
        int iterations = args.Length >= 3
            ? Math.Max(1, Int32.Parse(args[2]))
            : 20;
        string[] files = Directory.GetFiles(studentDirectory, "*.jpg")
            .OrderBy(path => path, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
        if (files.Length == 0)
        {
            Console.Error.WriteLine("No student JPEG files found.");
            return 3;
        }

        using (var sharedTemplate = new Bitmap(templatePath))
        {
            List<NormalizedRectangle> regions =
                QuestionDetector.DetectDetailed(sharedTemplate).Regions;
            int templateWidth = sharedTemplate.Width;
            int templateHeight = sharedTemplate.Height;
            if (regions.Count != 8)
            {
                Console.Error.WriteLine(
                    "Expected 8 question regions, detected {0}.", regions.Count);
                return 4;
            }

            var firstPass = RunBatch(
                sharedTemplate, templateWidth, templateHeight, files, regions);
            foreach (PageProbe page in firstPass.OrderBy(
                item => item.FileName,
                StringComparer.CurrentCultureIgnoreCase))
            {
                Console.WriteLine(
                    "{0}: rotation={1}; confidence={2:0.000}; correct={3}; incorrect={4}; elapsed={5}ms; {6}",
                    page.FileName,
                    page.Rotation,
                    page.Confidence,
                    page.CorrectCount,
                    page.IncorrectCount,
                    page.ElapsedMilliseconds,
                    String.IsNullOrEmpty(page.Error) ? "OK" : page.Error);
            }
            if (firstPass.Any(item => !String.IsNullOrEmpty(item.Error)))
            {
                return 5;
            }

            PageProbe rotated = firstPass.FirstOrDefault(item =>
                String.Equals(
                    item.FileName,
                    "周八.jpg",
                    StringComparison.CurrentCultureIgnoreCase));
            if (rotated == null || rotated.Rotation != 270)
            {
                Console.Error.WriteLine(
                    "The 90-degree sample was not corrected to orientation 270.");
                return 6;
            }

            long totalMilliseconds = firstPass.Sum(
                item => item.ElapsedMilliseconds);
            int totalPages = firstPass.Count;
            for (int iteration = 1; iteration < iterations; iteration++)
            {
                List<PageProbe> batch = RunBatch(
                    sharedTemplate, templateWidth, templateHeight, files, regions);
                PageProbe failed = batch.FirstOrDefault(item =>
                    !String.IsNullOrEmpty(item.Error));
                if (failed != null)
                {
                    Console.Error.WriteLine(
                        "Parallel iteration {0} failed for {1}: {2}",
                        iteration + 1,
                        failed.FileName,
                        failed.Error);
                    return 7;
                }
                totalMilliseconds += batch.Sum(
                    item => item.ElapsedMilliseconds);
                totalPages += batch.Count;
            }

            Console.WriteLine(
                "parallel-runs={0}; pages={1}; failures=0; average={2:0.0}ms/page",
                iterations,
                totalPages,
                totalMilliseconds / (double)Math.Max(1, totalPages));
            Console.WriteLine(
                "synthetic-assertions={0}; expected-correct={1}; expected-incorrect={2}; mismatches=0",
                totalPages * regions.Count,
                iterations * firstPass.Sum(item => item.CorrectCount),
                iterations * firstPass.Sum(item => item.IncorrectCount));
        }
        return 0;
    }

    private static List<PageProbe> RunBatch(
        Bitmap sharedTemplate,
        int templateWidth,
        int templateHeight,
        string[] files,
        IList<NormalizedRectangle> regions)
    {
        var results = new ConcurrentBag<PageProbe>();
        Parallel.ForEach(
            files,
            new ParallelOptions { MaxDegreeOfParallelism = 4 },
            delegate(string path)
            {
                var probe = new PageProbe
                {
                    FileName = Path.GetFileName(path)
                };
                var stopwatch = Stopwatch.StartNew();
                try
                {
                    using (var source = new Bitmap(path))
                    using (var aligned = PageAligner.Align(source, sharedTemplate))
                    {
                        if (aligned.Image == null ||
                            aligned.Image.Width != templateWidth ||
                            aligned.Image.Height != templateHeight)
                        {
                            throw new InvalidOperationException(
                                "Aligned image has an unexpected size.");
                        }
                        int studentIndex = GetSyntheticStudentIndex(
                            probe.FileName);
                        int questionIndex = 0;
                        foreach (NormalizedRectangle region in regions)
                        {
                            ClassificationResult classification =
                                MarkClassifier.Classify(aligned.Image, region);
                            if (classification.Decision == QuestionDecision.Unknown)
                            {
                                throw new InvalidOperationException(
                                    "Classifier returned an unknown decision.");
                            }
                            if (classification.IsCorrect)
                            {
                                probe.CorrectCount++;
                            }
                            else
                            {
                                probe.IncorrectCount++;
                            }
                            if (studentIndex >= 0)
                            {
                                int mode = (studentIndex + questionIndex * 2) % 7;
                                bool expectedCorrect =
                                    mode <= 2 || mode == 6;
                                if (classification.IsCorrect != expectedCorrect)
                                {
                                    throw new InvalidOperationException(
                                        String.Format(
                                            "Question {0} expected {1}, got {2} ({3}).",
                                            questionIndex + 1,
                                            expectedCorrect ? "correct" : "incorrect",
                                            classification.Label,
                                            classification.MarkKind));
                                }
                            }
                            probe.QuestionCount++;
                            questionIndex++;
                        }
                        probe.Rotation = aligned.OrientationDegrees;
                        probe.Confidence = aligned.Confidence;
                    }
                }
                catch (Exception exception)
                {
                    probe.Error = exception.ToString();
                }
                finally
                {
                    stopwatch.Stop();
                    probe.ElapsedMilliseconds = stopwatch.ElapsedMilliseconds;
                    results.Add(probe);
                }
            });
        return results.ToList();
    }

    private static int GetSyntheticStudentIndex(string fileName)
    {
        string name = Path.GetFileNameWithoutExtension(fileName);
        string[] names =
        {
            "张三", "李四", "王五", "赵六", "陈七", "周八"
        };
        for (int index = 0; index < names.Length; index++)
        {
            if (String.Equals(
                name,
                names[index],
                StringComparison.CurrentCultureIgnoreCase))
            {
                return index;
            }
        }
        return -1;
    }
}
