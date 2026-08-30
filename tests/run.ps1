[CmdletBinding()]
param(
    [string]$ProjectRoot = (Split-Path -Parent $PSScriptRoot),
    [string]$ObjectRoot,
    [ValidateRange(3, 100)]
    [int]$PipelineIterations = 3
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = "Stop"

$ProjectRoot = [IO.Path]::GetFullPath($ProjectRoot)
if ([String]::IsNullOrWhiteSpace($ObjectRoot)) {
    $ObjectRoot = Join-Path $ProjectRoot "obj\smoke-tests"
}
$ObjectRoot = [IO.Path]::GetFullPath($ObjectRoot)
$sourceRoot = Join-Path $ProjectRoot "src"
$testRoot = Join-Path $ProjectRoot "tests"

function Find-CSharpCompiler {
    $windowsRoot = [Environment]::GetFolderPath("Windows")
    $candidates = @(
        (Join-Path $windowsRoot "Microsoft.NET\Framework64\v4.0.30319\csc.exe"),
        (Join-Path $windowsRoot "Microsoft.NET\Framework\v4.0.30319\csc.exe")
    )
    foreach ($candidate in $candidates) {
        if (Test-Path -LiteralPath $candidate -PathType Leaf) {
            return $candidate
        }
    }
    throw ".NET Framework C# compiler (csc.exe) was not found."
}

function Find-FrameworkReferenceDirectory {
    $programFilesX86 = [Environment]::GetFolderPath("ProgramFilesX86")
    $frameworkRoot = Join-Path $programFilesX86 `
        "Reference Assemblies\Microsoft\Framework\.NETFramework"
    if (Test-Path -LiteralPath $frameworkRoot -PathType Container) {
        $directories = Get-ChildItem -LiteralPath $frameworkRoot -Directory |
            Where-Object { $_.Name -match '^v4\.' } |
            Sort-Object {
                try { [Version]($_.Name.Substring(1)) }
                catch { [Version]"0.0" }
            } -Descending
        foreach ($directory in $directories) {
            if (Test-Path -LiteralPath (Join-Path $directory.FullName "mscorlib.dll")) {
                return $directory.FullName
            }
        }
    }

    $windowsRoot = [Environment]::GetFolderPath("Windows")
    $fallback = Join-Path $windowsRoot "Microsoft.NET\Framework\v4.0.30319"
    if (Test-Path -LiteralPath (Join-Path $fallback "mscorlib.dll")) {
        return $fallback
    }
    throw ".NET Framework 4.x reference assemblies were not found."
}

function Find-ReferenceFile(
    [string]$Name,
    [string]$ReferenceRoot
) {
    $candidates = @(
        (Join-Path $ReferenceRoot $Name),
        (Join-Path (Join-Path $ReferenceRoot "Facades") $Name),
        (Join-Path (Join-Path $ReferenceRoot "WPF") $Name)
    )
    foreach ($candidate in $candidates) {
        if (Test-Path -LiteralPath $candidate -PathType Leaf) {
            return $candidate
        }
    }
    throw "Required .NET Framework reference not found: $Name"
}

function Invoke-CSharpCompiler(
    [string]$Compiler,
    [string]$ResponseName,
    [string]$Target,
    [string]$Output,
    [string]$MainType,
    [string[]]$References,
    [string[]]$Sources
) {
    $arguments = New-Object Collections.Generic.List[string]
    $arguments.Add("/nologo")
    $arguments.Add("/nostdlib+")
    $arguments.Add("/langversion:5")
    $arguments.Add("/target:" + $Target)
    $arguments.Add("/platform:anycpu")
    $arguments.Add("/optimize+")
    $arguments.Add("/out:" + $Output)
    if (-not [String]::IsNullOrWhiteSpace($MainType)) {
        $arguments.Add("/main:" + $MainType)
    }
    foreach ($reference in $References) {
        $arguments.Add("/reference:" + $reference)
    }
    foreach ($source in $Sources) {
        if (-not (Test-Path -LiteralPath $source -PathType Leaf)) {
            throw "Test source not found: $source"
        }
        $arguments.Add($source)
    }

    $responsePath = Join-Path $ObjectRoot $ResponseName
    $responseLines = foreach ($argument in $arguments) {
        if ($argument -match '[\s"]') {
            '"' + ($argument -replace '"', '\"') + '"'
        }
        else {
            $argument
        }
    }
    [IO.File]::WriteAllLines(
        $responsePath,
        [string[]]$responseLines,
        (New-Object Text.UTF8Encoding($true)))

    & $Compiler /noconfig ("@" + $responsePath)
    if ($LASTEXITCODE -ne 0) {
        throw "C# test compilation failed for $ResponseName (exit code $LASTEXITCODE)."
    }
}

function Invoke-SmokeExecutable(
    [string]$Name,
    [string]$Executable,
    [string[]]$Arguments
) {
    Write-Host ""
    Write-Host ("[smoke] " + $Name)
    $output = @(& $Executable @Arguments 2>&1)
    $exitCode = $LASTEXITCODE
    foreach ($line in $output) {
        Write-Host $line
    }
    if ($exitCode -ne 0) {
        throw "$Name failed (exit code $exitCode)."
    }
    return [string[]]$output
}

function Assert-ChildPath(
    [string]$Parent,
    [string]$Child
) {
    $parentFull = [IO.Path]::GetFullPath($Parent).TrimEnd(
        [IO.Path]::DirectorySeparatorChar,
        [IO.Path]::AltDirectorySeparatorChar) +
        [IO.Path]::DirectorySeparatorChar
    $childFull = [IO.Path]::GetFullPath($Child)
    if (-not $childFull.StartsWith(
        $parentFull,
        [StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing to reset a test path outside the object directory: $childFull"
    }
}

New-Item -ItemType Directory -Path $ObjectRoot -Force | Out-Null

$compiler = Find-CSharpCompiler
$referenceRoot = Find-FrameworkReferenceDirectory
$referenceNames = @(
    "mscorlib.dll",
    "System.dll",
    "System.Core.dll",
    "System.Data.dll",
    "System.Drawing.dll",
    "System.Xml.dll",
    "System.Xml.Linq.dll",
    "System.Runtime.Serialization.dll",
    "WindowsBase.dll"
)
$references = foreach ($name in $referenceNames) {
    Find-ReferenceFile $name $referenceRoot
}

Write-Host ("Smoke compiler: " + $compiler)
Write-Host ("Smoke references: " + $referenceRoot)

$testCore = Join-Path $ObjectRoot "ExerciseMarkAnalyzer.TestCore.dll"
Invoke-CSharpCompiler `
    $compiler `
    "test-core.rsp" `
    "library" `
    $testCore `
    "" `
    $references `
    @(
        (Join-Path $sourceRoot "Core\Models.cs"),
        (Join-Path $sourceRoot "Core\ImageAnalysis.cs"),
        (Join-Path $sourceRoot "Core\QuestionEvaluationService.cs"),
        (Join-Path $sourceRoot "Core\XlsxExporter.cs")
    )

$testReferences = @($references) + @($testCore)

$generator = Join-Path $ObjectRoot "GenerateSyntheticData.exe"
Invoke-CSharpCompiler `
    $compiler `
    "synthetic-generator.rsp" `
    "exe" `
    $generator `
    "GenerateSyntheticData" `
    $references `
    @((Join-Path $testRoot "GenerateSyntheticData.cs"))

$detector = Join-Path $ObjectRoot "DetectorSmoke.exe"
Invoke-CSharpCompiler `
    $compiler `
    "detector-smoke.rsp" `
    "exe" `
    $detector `
    "DetectorSmoke" `
    $testReferences `
    @((Join-Path $testRoot "DetectorSmoke.cs"))

$pipeline = Join-Path $ObjectRoot "ImagePipelineSmoke.exe"
Invoke-CSharpCompiler `
    $compiler `
    "pipeline-smoke.rsp" `
    "exe" `
    $pipeline `
    "ImagePipelineSmoke" `
    $testReferences `
    @((Join-Path $testRoot "ImagePipelineSmoke.cs"))

$xlsxSource = Join-Path $ObjectRoot "XlsxFourSheetSmoke.cs"
$xlsxCode = @'
using ExerciseMarkAnalyzer.Core;
using System;
using System.IO;
using System.IO.Packaging;
using System.Text;

internal static class XlsxFourSheetSmoke
{
    public static int Main(string[] args)
    {
        if (args.Length != 1)
        {
            return 2;
        }

        string path = Path.GetFullPath(args[0]);
        var snapshot = new StatisticsSnapshot();
        var question = new QuestionSummary
        {
            QuestionId = "q1",
            QuestionNumber = "1",
            CorrectCount = 5,
            IncorrectCount = 1,
            TotalStudents = 6,
            EvaluatedCount = 6,
            CorrectRate = 5.0 / 6.0,
            ErrorRate = 1.0 / 6.0
        };
        snapshot.QuestionSummaries.Add(question);
        snapshot.TopErrorQuestions.Add(question);
        snapshot.StudentSummaries.Add(new StudentSummary
        {
            StudentPageId = "s1",
            StudentName = "张三",
            CorrectCount = 7,
            IncorrectCount = 1,
            TotalQuestions = 8,
            EvaluatedCount = 8,
            CorrectRate = 0.875,
            ErrorRate = 0.125
        });
        snapshot.Anomalies.Add(new AnomalyRecord
        {
            Kind = AnomalyKind.LowConfidence,
            StudentPageId = "s1",
            StudentName = "张三",
            QuestionId = "q1",
            QuestionNumber = "1",
            Message = "离线冒烟测试",
            Confidence = 0.49,
            RequiresReview = true
        });

        XlsxExporter.Export(path, snapshot);
        if (!File.Exists(path) || new FileInfo(path).Length < 1024)
        {
            return 3;
        }

        using (Package package = Package.Open(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read))
        {
            Uri workbookUri = Part("xl/workbook.xml");
            Uri stylesUri = Part("xl/styles.xml");
            if (!package.PartExists(workbookUri) ||
                !package.PartExists(stylesUri))
            {
                return 4;
            }

            for (int index = 1; index <= 4; index++)
            {
                if (!package.PartExists(Part(
                    "xl/worksheets/sheet" + index + ".xml")))
                {
                    return 5 + index;
                }
            }

            string workbook = ReadPart(package, workbookUri);
            string[] names =
            {
                "每题统计", "学生统计", "错误率排序", "识别异常"
            };
            foreach (string name in names)
            {
                if (workbook.IndexOf(name, StringComparison.Ordinal) < 0)
                {
                    return 10;
                }
            }

            string questionSheet = ReadPart(
                package,
                Part("xl/worksheets/sheet1.xml"));
            string studentSheet = ReadPart(
                package,
                Part("xl/worksheets/sheet2.xml"));
            string anomalySheet = ReadPart(
                package,
                Part("xl/worksheets/sheet4.xml"));
            if (questionSheet.IndexOf(
                    "state=\"frozen\"",
                    StringComparison.Ordinal) < 0 ||
                studentSheet.IndexOf(
                    "错误率",
                    StringComparison.Ordinal) < 0 ||
                anomalySheet.IndexOf(
                    "需复核",
                    StringComparison.Ordinal) < 0)
            {
                return 11;
            }
        }

        Console.WriteLine(
            "xlsx-sheets=4; frozen-header=yes; chinese-path=yes; status=OK");
        return 0;
    }

    private static Uri Part(string path)
    {
        return PackUriHelper.CreatePartUri(
            new Uri(path, UriKind.Relative));
    }

    private static string ReadPart(Package package, Uri uri)
    {
        using (Stream stream = package.GetPart(uri).GetStream(
            FileMode.Open,
            FileAccess.Read))
        using (var reader = new StreamReader(
            stream,
            Encoding.UTF8,
            true))
        {
            return reader.ReadToEnd();
        }
    }
}
'@
[IO.File]::WriteAllText(
    $xlsxSource,
    $xlsxCode,
    (New-Object Text.UTF8Encoding($true)))

$xlsxSmoke = Join-Path $ObjectRoot "XlsxFourSheetSmoke.exe"
Invoke-CSharpCompiler `
    $compiler `
    "xlsx-smoke.rsp" `
    "exe" `
    $xlsxSmoke `
    "XlsxFourSheetSmoke" `
    $testReferences `
    @($xlsxSource)

$applicationDependency = Join-Path `
    (Join-Path $ProjectRoot "dist") `
    "练习批改统计.exe"
if (-not (Test-Path -LiteralPath $applicationDependency -PathType Leaf)) {
    throw "Application dependency for orientation regression was not found."
}
$orientationDependency = Join-Path $ObjectRoot "练习批改统计.exe"
Copy-Item `
    -LiteralPath $applicationDependency `
    -Destination $orientationDependency `
    -Force
$orientationSmoke = Join-Path $ObjectRoot "ReferenceOrientationSmoke.exe"
$orientationReferences = @($references) + @($orientationDependency)
Invoke-CSharpCompiler `
    $compiler `
    "orientation-smoke.rsp" `
    "exe" `
    $orientationSmoke `
    "ReferenceOrientationSmoke" `
    $orientationReferences `
    @((Join-Path $testRoot "ReferenceOrientationSmoke.cs"))

$a3Smoke = Join-Path $ObjectRoot "A3PortraitSmoke.exe"
Invoke-CSharpCompiler `
    $compiler `
    "a3-portrait-smoke.rsp" `
    "exe" `
    $a3Smoke `
    "A3PortraitSmoke" `
    $orientationReferences `
    @((Join-Path $testRoot "A3PortraitSmoke.cs"))

$jpegImportSmoke = Join-Path $ObjectRoot "JpegImportSmoke.exe"
Invoke-CSharpCompiler `
    $compiler `
    "jpeg-import-smoke.rsp" `
    "exe" `
    $jpegImportSmoke `
    "JpegImportSmoke" `
    $orientationReferences `
    @((Join-Path $testRoot "JpegImportSmoke.cs"))

$thinPenSmoke = Join-Path $ObjectRoot "ThinPenMarkRegression.exe"
Invoke-CSharpCompiler `
    $compiler `
    "thin-pen-mark-regression.rsp" `
    "exe" `
    $thinPenSmoke `
    "ThinPenMarkRegression" `
    $testReferences `
    @((Join-Path $testRoot "ThinPenMarkRegression.cs"))

$questionModeSmoke = Join-Path `
    $ObjectRoot `
    "QuestionEvaluationModeRegression.exe"
Invoke-CSharpCompiler `
    $compiler `
    "question-evaluation-mode-regression.rsp" `
    "exe" `
    $questionModeSmoke `
    "QuestionEvaluationModeRegression" `
    $orientationReferences `
    @((Join-Path $testRoot "QuestionEvaluationModeRegression.cs"))

$answerAreaDetectorSmoke = Join-Path `
    $ObjectRoot `
    "AnswerAreaDetectorRegression.exe"
Invoke-CSharpCompiler `
    $compiler `
    "answer-area-detector-regression.rsp" `
    "exe" `
    $answerAreaDetectorSmoke `
    "AnswerAreaDetectorRegression" `
    $orientationReferences `
    @((Join-Path $testRoot "AnswerAreaDetectorRegression.cs"))

$syntheticRoot = Join-Path $ObjectRoot "synthetic-data"
Assert-ChildPath $ObjectRoot $syntheticRoot
if (Test-Path -LiteralPath $syntheticRoot) {
    Remove-Item -LiteralPath $syntheticRoot -Recurse -Force
}
New-Item -ItemType Directory -Path $syntheticRoot -Force | Out-Null

$generatorOutput = Invoke-SmokeExecutable `
    "generate deterministic synthetic data" `
    $generator `
    @($syntheticRoot)

$templatePath = Join-Path $syntheticRoot "标准练习.png"
$studentsPath = Join-Path $syntheticRoot "students"
if (-not (Test-Path -LiteralPath $templatePath -PathType Leaf)) {
    throw "Synthetic template was not generated."
}
$studentFiles = @(
    Get-ChildItem -LiteralPath $studentsPath -Filter "*.jpg" -File |
        Sort-Object Name
)
if ($studentFiles.Count -ne 6) {
    throw "Expected exactly 6 synthetic student pages, found $($studentFiles.Count)."
}
Write-Host "Synthetic data: template=1; student-pages=6"

$detectorOutput = Invoke-SmokeExecutable `
    "automatic question detection (exactly 8)" `
    $detector `
    @($templatePath)
if (-not ($detectorOutput -match '^regions=8;')) {
    throw "Detector output did not report exactly 8 question regions."
}

$orientationOutput = Invoke-SmokeExecutable `
    "reference content orientation 0/90/180/270 + ambiguous rejection" `
    $orientationSmoke `
    @(
        $templatePath,
        (Join-Path $studentsPath "周八.jpg")
    )
if (-not ($orientationOutput -match `
        '^orientation-regression=OK; rotations=4; blank-rejected=yes; declared-upright-fallback=yes; sideways-reference=8; temporary-directories=clean$')) {
    throw "Reference orientation regression did not confirm all directions and cleanup."
}

$a3Output = Invoke-SmokeExecutable `
    "A3 portrait two-column detection" `
    $a3Smoke `
    @()
if (-not ($a3Output -match '^a3-portrait=PASS$')) {
    throw "A3 portrait regression did not confirm both columns."
}

$jpegTestRoot = Join-Path $ObjectRoot "jpeg-import"
Assert-ChildPath $ObjectRoot $jpegTestRoot
if (Test-Path -LiteralPath $jpegTestRoot) {
    Remove-Item -LiteralPath $jpegTestRoot -Recurse -Force
}
$jpegOutput = Invoke-SmokeExecutable `
    "JPEG/JPG lower- and upper-case folder import" `
    $jpegImportSmoke `
    @(
        (Join-Path $studentsPath "张三.jpg"),
        $jpegTestRoot
    )
if (-not ($jpegOutput -match `
        '^jpeg-import=PASS; files=2; extensions=\.JPEG,\.jpeg; decoded=2; folder-scan=yes$')) {
    throw "JPEG import regression did not confirm both extension cases."
}

$thinPenTestRoot = Join-Path $ObjectRoot "thin-pen-regression"
Assert-ChildPath $ObjectRoot $thinPenTestRoot
if (Test-Path -LiteralPath $thinPenTestRoot) {
    Remove-Item -LiteralPath $thinPenTestRoot -Recurse -Force
}
New-Item -ItemType Directory -Path $thinPenTestRoot -Force | Out-Null
$thinPenOutput = Invoke-SmokeExecutable `
    "1-4px pen/ballpoint marks with JPEG and scaling" `
    $thinPenSmoke `
    @($thinPenTestRoot)
if (-not ($thinPenOutput -match `
        '^thin-pen=PASS; widths=1,2,3,4; antialias=yes; jpeg=yes; scale=70%; real-ink=yes; compact=24px; blank=no-false-positive; warm-shadow=no-false-positive; printed-red=suppressed$')) {
    throw "Thin pen/ballpoint regression did not satisfy every mark and negative case."
}

$questionModeTestRoot = Join-Path `
    $ObjectRoot `
    "question-evaluation-mode-regression"
Assert-ChildPath $ObjectRoot $questionModeTestRoot
if (Test-Path -LiteralPath $questionModeTestRoot) {
    Remove-Item -LiteralPath $questionModeTestRoot -Recurse -Force
}
New-Item `
    -ItemType Directory `
    -Path $questionModeTestRoot `
    -Force | Out-Null
$questionModeOutput = Invoke-SmokeExecutable `
    "multi-blank detail and whole-question any-error rules" `
    $questionModeSmoke `
    @($questionModeTestRoot)
if (-not ($questionModeOutput -match `
        '^question-modes=PASS; multi-blank=3; per-blank=independent; aggregate=incorrect>unknown>correct; zero-area=unknown; foreign-child=ignored; gap-error=whole-guard; statistics=parent-only; whole-question=any-error; outside-error=ignored$')) {
    throw "Question evaluation mode regression did not satisfy every child and aggregate rule."
}

$answerAreaDetectorTestRoot = Join-Path `
    $ObjectRoot `
    "answer-area-detector-regression"
Assert-ChildPath $ObjectRoot $answerAreaDetectorTestRoot
if (Test-Path -LiteralPath $answerAreaDetectorTestRoot) {
    Remove-Item `
        -LiteralPath $answerAreaDetectorTestRoot `
        -Recurse `
        -Force
}
New-Item `
    -ItemType Directory `
    -Path $answerAreaDetectorTestRoot `
    -Force | Out-Null
$answerAreaDetectorOutput = Invoke-SmokeExecutable `
    "answer-area geometry detection and false-positive guards" `
    $answerAreaDetectorSmoke `
    @($answerAreaDetectorTestRoot)
if (-not ($answerAreaDetectorOutput -match `
        '^answer-area-detector=PASS; mixed=3; underline=1; box=1; parenthesis=1; numbered-parenthesis=ignored; straight-strokes=ignored; table=ignored; full-width-divider=ignored; coordinates=page-normalized$')) {
    throw "Answer-area detector regression did not satisfy every positive and negative geometry case."
}

$pipelineOutput = Invoke-SmokeExecutable `
    ("parallel alignment/classification x" + $PipelineIterations) `
    $pipeline `
    @(
        $templatePath,
        $studentsPath,
        $PipelineIterations.ToString([Globalization.CultureInfo]::InvariantCulture)
    )
$summaryPattern = "^parallel-runs=" + $PipelineIterations +
    "; pages=" + (6 * $PipelineIterations) +
    "; failures=0;"
if (-not ($pipelineOutput -match $summaryPattern)) {
    throw "Pipeline output did not confirm all repeated parallel runs."
}
if (-not ($pipelineOutput -match '^周八\.jpg: rotation=270;')) {
    throw "Pipeline output did not confirm the required 270-degree correction."
}

$xlsxPath = Join-Path $syntheticRoot "四表检查.xlsx"
$xlsxOutput = Invoke-SmokeExecutable `
    "XLSX fixed four-sheet export" `
    $xlsxSmoke `
    @($xlsxPath)
if (-not ($xlsxOutput -match 'xlsx-sheets=4;')) {
    throw "XLSX smoke output did not confirm all four sheets."
}

Write-Host ""
Write-Host (
    "Offline smoke suite passed: regions=8; student-pages=6; " +
    "reference-orientations=4; blank-rejected=yes; declared-upright-fallback=yes; " +
    "sideways-reference=8; a3-portrait=pass; jpeg-import=pass; thin-pen=pass; " +
    "question-modes=pass; multi-blank=3; whole-question=any-error; " +
    "answer-area-detector=pass; mixed-answer-areas=3; negatives=pass; " +
    "parallel-runs=" + $PipelineIterations +
    "; failures=0; rotation=270; xlsx-sheets=4.")
$global:LASTEXITCODE = 0
