[CmdletBinding()]
param(
    [string]$ProjectRoot,
    [string]$TemplatePath,
    [string]$ObjectRoot,
    [ValidateRange(1, 150)]
    [int]$Count = 150,
    [int]$Seed = 20260728,
    [ValidateRange(0.01, 1.0)]
    [double]$StableFraction = 0.85,
    [ValidateRange(0.0, 0.5)]
    [double]$ClassificationPadding = 0.0,
    [switch]$ConsensusUiOnly,
    [switch]$NoConsensus,
    [switch]$CompareConsensus,
    [switch]$Strict
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = "Stop"

if ([String]::IsNullOrWhiteSpace($ProjectRoot)) {
    $scriptDirectory = Split-Path -Parent $MyInvocation.MyCommand.Path
    $ProjectRoot = Split-Path -Parent $scriptDirectory
}
$ProjectRoot = [IO.Path]::GetFullPath($ProjectRoot)
if ([String]::IsNullOrWhiteSpace($TemplatePath)) {
    $templateCandidates = @(
        $env:EXERCISEMARK_TEMPLATE_PATH,
        (Join-Path $ProjectRoot "obj\hundred-batch\baseline-template.png")
    ) | Where-Object { -not [String]::IsNullOrWhiteSpace($_) }
    $TemplatePath = $templateCandidates |
        Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } |
        Select-Object -First 1
    if ([String]::IsNullOrWhiteSpace($TemplatePath)) {
        throw "No pressure-test template was found. Pass -TemplatePath explicitly."
    }
}
$TemplatePath = [IO.Path]::GetFullPath($TemplatePath)
if ([String]::IsNullOrWhiteSpace($ObjectRoot)) {
    $ObjectRoot = Join-Path $ProjectRoot "obj\hundred-batch"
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
    [string]$ReferenceRoot,
    [bool]$Required = $true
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
    if ($Required) {
        throw "Required .NET Framework reference not found: $Name"
    }
    return $null
}

function Find-WindowsMetadata {
    $programFilesX86 = [Environment]::GetFolderPath("ProgramFilesX86")
    $unionRoot = Join-Path $programFilesX86 "Windows Kits\10\UnionMetadata"
    if (Test-Path -LiteralPath $unionRoot -PathType Container) {
        $metadata = Get-ChildItem `
            -LiteralPath $unionRoot `
            -Recurse `
            -Filter "Windows.winmd" `
            -File |
            Sort-Object FullName -Descending |
            Select-Object -First 1
        if ($null -ne $metadata) {
            return @($metadata.FullName)
        }
    }

    $windowsRoot = [Environment]::GetFolderPath("Windows")
    $systemMetadataRoot = Join-Path $windowsRoot "System32\WinMetadata"
    if (Test-Path -LiteralPath $systemMetadataRoot -PathType Container) {
        return @(
            Get-ChildItem `
                -LiteralPath $systemMetadataRoot `
                -Filter "*.winmd" `
                -File |
                Sort-Object FullName |
                ForEach-Object { $_.FullName }
        )
    }
    return @()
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
        throw "Refusing to reset a path outside the test object directory: $childFull"
    }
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
    $arguments.Add("/debug:pdbonly")
    $arguments.Add("/out:" + $Output)
    if (-not [String]::IsNullOrWhiteSpace($MainType)) {
        $arguments.Add("/main:" + $MainType)
    }
    foreach ($reference in $References) {
        if (-not [String]::IsNullOrWhiteSpace($reference)) {
            $arguments.Add("/reference:" + $reference)
        }
    }
    foreach ($source in $Sources) {
        if (-not (Test-Path -LiteralPath $source -PathType Leaf)) {
            throw "Pressure-test source not found: $source"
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
        throw "C# compilation failed for $ResponseName (exit code $LASTEXITCODE)."
    }
}

function Invoke-TestExecutable(
    [string]$Name,
    [string]$Executable,
    [string[]]$Arguments
) {
    Write-Host ""
    Write-Host ("[hundred] " + $Name)
    & $Executable @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "$Name failed (exit code $LASTEXITCODE)."
    }
}

if (-not (Test-Path -LiteralPath $TemplatePath -PathType Leaf)) {
    throw "Pressure-test template not found: $TemplatePath"
}
New-Item -ItemType Directory -Path $ObjectRoot -Force | Out-Null

$compiler = Find-CSharpCompiler
$referenceRoot = Find-FrameworkReferenceDirectory
$baseReferenceNames = @(
    "mscorlib.dll",
    "System.dll",
    "System.Core.dll",
    "System.Drawing.dll",
    "System.Xml.dll",
    "System.Runtime.Serialization.dll"
)
$baseReferences = foreach ($name in $baseReferenceNames) {
    Find-ReferenceFile $name $referenceRoot
}
$runtimeReference = Find-ReferenceFile "System.Runtime.dll" $referenceRoot $false
$windowsRuntimeReference = Find-ReferenceFile `
    "System.Runtime.WindowsRuntime.dll" `
    $referenceRoot `
    $false
$interopWindowsRuntimeReference = Find-ReferenceFile `
    "System.Runtime.InteropServices.WindowsRuntime.dll" `
    $referenceRoot `
    $false
$windowsMetadata = @(Find-WindowsMetadata)
if ($windowsMetadata.Count -eq 0) {
    throw "Windows metadata was not found; Windows.Data.Pdf cannot be compiled."
}
$coreReferences = @($baseReferences) +
    @(
        $runtimeReference,
        $windowsRuntimeReference,
        $interopWindowsRuntimeReference
    ) +
    @($windowsMetadata)

Write-Host ("Compiler: " + $compiler)
Write-Host ("Framework references: " + $referenceRoot)
Write-Host ("Windows metadata: " + $windowsMetadata.Count + " file(s)")

$testCore = Join-Path $ObjectRoot "ExerciseMarkAnalyzer.HundredCore.dll"
Invoke-CSharpCompiler `
    $compiler `
    "hundred-core.rsp" `
    "library" `
    $testCore `
    "" `
    $coreReferences `
    @(
        (Join-Path $sourceRoot "Core\Models.cs"),
        (Join-Path $sourceRoot "Core\DocumentImporter.cs"),
        (Join-Path $sourceRoot "Core\ImageAnalysis.cs"),
        (Join-Path $sourceRoot "Core\QuestionAnchorDetector.cs"),
        (Join-Path $sourceRoot "Core\QuestionEvaluationService.cs"),
        (Join-Path $sourceRoot "Core\BatchPrintedRedMask.cs")
    )

$generator = Join-Path $ObjectRoot "GenerateHundredBatch.exe"
Invoke-CSharpCompiler `
    $compiler `
    "hundred-generator.rsp" `
    "exe" `
    $generator `
    "GenerateHundredBatch" `
    $baseReferences `
    @((Join-Path $testRoot "GenerateHundredBatch.cs"))

$smoke = Join-Path $ObjectRoot "HundredBatchSmoke.exe"
Invoke-CSharpCompiler `
    $compiler `
    "hundred-smoke.rsp" `
    "exe" `
    $smoke `
    "HundredBatchSmoke" `
    (@($coreReferences) + @($testCore)) `
    @((Join-Path $testRoot "HundredBatchSmoke.cs"))

$erosionGuard = Join-Path $ObjectRoot "ConsensusErosionGuard.exe"
Invoke-CSharpCompiler `
    $compiler `
    "consensus-erosion-guard.rsp" `
    "exe" `
    $erosionGuard `
    "ConsensusErosionGuard" `
    (@($coreReferences) + @($testCore)) `
    @((Join-Path $testRoot "ConsensusErosionGuard.cs"))

$dataRoot = Join-Path $ObjectRoot "data"
Assert-ChildPath $ObjectRoot $dataRoot
if (Test-Path -LiteralPath $dataRoot) {
    Remove-Item -LiteralPath $dataRoot -Recurse -Force
}
New-Item -ItemType Directory -Path $dataRoot -Force | Out-Null
foreach ($cacheName in @(
    "import-cache",
    "aligned-cache",
    "erosion-guard-data",
    "tick-failure-crops"
)) {
    $cachePath = Join-Path $ObjectRoot $cacheName
    Assert-ChildPath $ObjectRoot $cachePath
    if (Test-Path -LiteralPath $cachePath) {
        Remove-Item -LiteralPath $cachePath -Recurse -Force
    }
}

Invoke-TestExecutable `
    "generate deterministic photo variants" `
    $generator `
    @(
        $TemplatePath,
        $dataRoot,
        $Count.ToString([Globalization.CultureInfo]::InvariantCulture),
        $Seed.ToString([Globalization.CultureInfo]::InvariantCulture)
    )

$copiedTemplate = Join-Path $dataRoot "template.png"
$pagesDirectory = Join-Path $dataRoot "pages"
$manifestPath = Join-Path $dataRoot "manifest.tsv"
$reportPath = Join-Path $ObjectRoot "hundred-batch-report.json"
$smokeArguments = @(
    $copiedTemplate,
    $pagesDirectory,
    $manifestPath,
    $reportPath,
    (
        "--seed=" +
        $Seed.ToString([Globalization.CultureInfo]::InvariantCulture)
    ),
    (
        "--stable-fraction=" +
        $StableFraction.ToString(
            "0.00",
            [Globalization.CultureInfo]::InvariantCulture)
    )
)
if ($ClassificationPadding -gt 0.0) {
    $smokeArguments += (
        "--classification-padding=" +
        $ClassificationPadding.ToString(
            "0.000",
            [Globalization.CultureInfo]::InvariantCulture)
    )
}
if ($ConsensusUiOnly) {
    $smokeArguments += "--consensus-ui-only"
}
if ($Strict) {
    $smokeArguments += "--strict"
}
if ($NoConsensus) {
    $smokeArguments += "--no-consensus"
}
Invoke-TestExecutable `
    ("import, align, classify and aggregate " + $Count + " pages") `
    $smoke `
    $smokeArguments

$comparisonReport = $null
if ($CompareConsensus -and -not $NoConsensus) {
    $comparisonReport = Join-Path `
        $ObjectRoot `
        "hundred-batch-report-no-consensus.json"
    $comparisonArguments = @(
        $copiedTemplate,
        $pagesDirectory,
        $manifestPath,
        $comparisonReport,
        (
            "--seed=" +
            $Seed.ToString(
                [Globalization.CultureInfo]::InvariantCulture)
        ),
        "--no-consensus"
    )
    if ($ClassificationPadding -gt 0.0) {
        $comparisonArguments += (
            "--classification-padding=" +
            $ClassificationPadding.ToString(
                "0.000",
                [Globalization.CultureInfo]::InvariantCulture)
        )
    }
    if ($ConsensusUiOnly) {
        $comparisonArguments += "--consensus-ui-only"
    }
    Invoke-TestExecutable `
        ("run no-consensus A/B baseline on the same " + $Count + " pages") `
        $smoke `
        $comparisonArguments
}

$guardData = Join-Path $ObjectRoot "erosion-guard-data"
$guardReport = Join-Path $ObjectRoot "consensus-erosion-guard.json"
Invoke-TestExecutable `
    "run fixed-position and dense-ink consensus erosion guards" `
    $erosionGuard `
    @($guardData, $guardReport, "32")

Write-Host ""
Write-Host ("Batch pressure report: " + $reportPath)
if (-not [String]::IsNullOrWhiteSpace($comparisonReport)) {
    Write-Host ("No-consensus A/B report: " + $comparisonReport)
}
Write-Host ("Consensus erosion guard report: " + $guardReport)
Write-Host (
    "Repeat: powershell -ExecutionPolicy Bypass -File .\tests\run-hundred.ps1 " +
    "-TemplatePath `"" + $TemplatePath + "`" -Count " + $Count +
    " -Seed " + $Seed +
    " -StableFraction " +
    $StableFraction.ToString(
        "0.00",
        [Globalization.CultureInfo]::InvariantCulture) +
    ($(if ($ClassificationPadding -gt 0.0) {
        " -ClassificationPadding " +
        $ClassificationPadding.ToString(
            "0.000",
            [Globalization.CultureInfo]::InvariantCulture)
    } else { "" })) +
    ($(if ($ConsensusUiOnly) { " -ConsensusUiOnly" } else { "" })) +
    ($(if ($NoConsensus) { " -NoConsensus" } else { "" })) +
    ($(if ($CompareConsensus) { " -CompareConsensus" } else { "" })) +
    ($(if ($Strict) { " -Strict" } else { "" })))
$global:LASTEXITCODE = 0
