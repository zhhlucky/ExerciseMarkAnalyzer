[CmdletBinding()]
param(
    [switch]$RunTests,
    [switch]$Package
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = "Stop"

$projectRoot = $PSScriptRoot
$sourceRoot = Join-Path $projectRoot "src"
$installerSource = Join-Path $projectRoot "installer\Setup.cs"
$outputRoot = Join-Path $projectRoot "dist"
$objectRoot = Join-Path $projectRoot "obj"
$applicationPath = Join-Path $outputRoot "练习批改统计.exe"
$installerPath = Join-Path $outputRoot "练习批改统计-安装版.exe"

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
    $frameworkRoot = Join-Path $programFilesX86 "Reference Assemblies\Microsoft\Framework\.NETFramework"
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

function Find-ReferenceFile([string]$name, [string]$referenceRoot) {
    $direct = Join-Path $referenceRoot $name
    if (Test-Path -LiteralPath $direct -PathType Leaf) {
        return $direct
    }
    $facade = Join-Path (Join-Path $referenceRoot "Facades") $name
    if (Test-Path -LiteralPath $facade -PathType Leaf) {
        return $facade
    }
    $wpf = Join-Path (Join-Path $referenceRoot "WPF") $name
    if (Test-Path -LiteralPath $wpf -PathType Leaf) {
        return $wpf
    }
    return $null
}

function Find-WindowsMetadata {
    $programFilesX86 = [Environment]::GetFolderPath("ProgramFilesX86")
    $kitsRoot = Join-Path $programFilesX86 "Windows Kits\10"
    $unionRoot = Join-Path $kitsRoot "UnionMetadata"
    if (Test-Path -LiteralPath $unionRoot -PathType Container) {
        $metadata = Get-ChildItem -LiteralPath $unionRoot -Recurse -Filter "Windows.winmd" -File |
            Sort-Object FullName -Descending |
            Select-Object -First 1
        if ($null -ne $metadata) {
            return @($metadata.FullName)
        }
    }

    $windowsRoot = [Environment]::GetFolderPath("Windows")
    $systemMetadataRoot = Join-Path $windowsRoot "System32\WinMetadata"
    if (Test-Path -LiteralPath $systemMetadataRoot -PathType Container) {
        $metadata = Get-ChildItem -LiteralPath $systemMetadataRoot -Filter "*.winmd" -File |
            Sort-Object FullName |
            ForEach-Object { $_.FullName }
        if ($metadata.Count -gt 0) {
            return @($metadata)
        }
    }
    return @()
}

function Invoke-CSharpCompiler(
    [string]$compiler,
    [string[]]$arguments,
    [string]$responseName
) {
    $responsePath = Join-Path $objectRoot $responseName
    $responseArguments = @($arguments | Where-Object { $_ -ne "/noconfig" })
    $responseLines = foreach ($argument in $responseArguments) {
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

    & $compiler /noconfig ("@" + $responsePath)
    if ($LASTEXITCODE -ne 0) {
        throw "C# compilation failed (exit code $LASTEXITCODE)."
    }
}

function New-CompilerArguments(
    [string]$target,
    [string]$output,
    [string[]]$sources,
    [string[]]$references,
    [string]$mainType
) {
    $arguments = New-Object Collections.Generic.List[string]
    $arguments.Add("/nologo")
    $arguments.Add("/noconfig")
    $arguments.Add("/nostdlib+")
    $arguments.Add("/langversion:5")
    $arguments.Add("/target:" + $target)
    $arguments.Add("/platform:anycpu")
    $arguments.Add("/optimize+")
    $arguments.Add("/debug:pdbonly")
    $arguments.Add("/filealign:512")
    $arguments.Add("/out:" + $output)
    if (-not [String]::IsNullOrEmpty($mainType)) {
        $arguments.Add("/main:" + $mainType)
    }
    foreach ($reference in $references) {
        $arguments.Add("/reference:" + $reference)
    }
    foreach ($source in $sources) {
        $arguments.Add($source)
    }
    return $arguments.ToArray()
}

if (-not (Test-Path -LiteralPath $sourceRoot -PathType Container)) {
    throw "Source directory not found: $sourceRoot"
}
if (-not (Test-Path -LiteralPath $installerSource -PathType Leaf)) {
    throw "Installer source not found: $installerSource"
}

New-Item -ItemType Directory -Path $outputRoot -Force | Out-Null
New-Item -ItemType Directory -Path $objectRoot -Force | Out-Null

$csc = Find-CSharpCompiler
$frameworkReferences = Find-FrameworkReferenceDirectory
Write-Host ("Compiler: " + $csc)
Write-Host ("Framework references: " + $frameworkReferences)

$requiredNames = @(
    "mscorlib.dll",
    "System.dll",
    "System.Core.dll",
    "System.Data.dll",
    "System.Xml.dll",
    "System.Xml.Linq.dll",
    "System.Configuration.dll",
    "System.Drawing.dll",
    "System.Windows.Forms.dll",
    "System.Numerics.dll",
    "System.Runtime.Serialization.dll",
    "WindowsBase.dll",
    "PresentationCore.dll",
    "PresentationFramework.dll",
    "System.Xaml.dll"
)
$optionalNames = @(
    "System.IO.Compression.dll",
    "System.IO.Compression.FileSystem.dll",
    "System.Runtime.dll",
    "System.Runtime.Extensions.dll",
    "System.Runtime.WindowsRuntime.dll",
    "System.Runtime.InteropServices.WindowsRuntime.dll"
)

$applicationReferences = New-Object Collections.Generic.List[string]
foreach ($name in $requiredNames) {
    $reference = Find-ReferenceFile $name $frameworkReferences
    if ($null -eq $reference) {
        throw "Required .NET Framework reference not found: $name"
    }
    $applicationReferences.Add($reference)
}
foreach ($name in $optionalNames) {
    $reference = Find-ReferenceFile $name $frameworkReferences
    if ($null -ne $reference) {
        $applicationReferences.Add($reference)
    }
}

$windowsMetadata = @(Find-WindowsMetadata)
if ($windowsMetadata.Count -gt 0) {
    foreach ($metadataFile in $windowsMetadata) {
        $applicationReferences.Add($metadataFile)
    }
    Write-Host ("Windows metadata: " + $windowsMetadata.Count + " file(s)")
}
else {
    Write-Host "Windows.winmd not found; continuing because WinRT APIs may not be used."
}

$applicationSources = Get-ChildItem -LiteralPath $sourceRoot -Recurse -Filter "*.cs" -File |
    Sort-Object FullName |
    ForEach-Object { $_.FullName }
if ($applicationSources.Count -eq 0) {
    throw "No C# source files were found under $sourceRoot"
}

Write-Host ("Compiling application (" + $applicationSources.Count + " source files)...")
$applicationArguments = New-CompilerArguments `
    "winexe" `
    $applicationPath `
    $applicationSources `
    $applicationReferences.ToArray() `
    "ExerciseMarkAnalyzer.Program"
Invoke-CSharpCompiler $csc $applicationArguments "application.rsp"

$explicitMode = $PSBoundParameters.ContainsKey("RunTests") -or
    $PSBoundParameters.ContainsKey("Package")
$buildPackage = $Package.IsPresent -or -not $explicitMode

if ($RunTests) {
    $testScript = Join-Path $projectRoot "tests\run.ps1"
    if (Test-Path -LiteralPath $testScript -PathType Leaf) {
        Write-Host "Running deterministic offline smoke suite..."
        & $testScript `
            -ProjectRoot $projectRoot `
            -ObjectRoot (Join-Path $objectRoot "smoke-tests") `
            -PipelineIterations 3
        if ($LASTEXITCODE -ne 0) {
            throw "Project tests failed (exit code $LASTEXITCODE)."
        }
    }
    else {
        Write-Host "Running built-in XLSX smoke test..."
        $smokeSource = Join-Path $objectRoot "BuildSmokeTests.cs"
        $smokeCode = @'
using System;
using System.Data;
using System.IO;
using System.IO.Packaging;
using ExerciseMarkAnalyzer.Core;

namespace ExerciseMarkAnalyzer
{
    internal static class BuildSmokeTests
    {
        [STAThread]
        private static int Main()
        {
            string path = Path.Combine(Path.GetTempPath(), "ExerciseMarkAnalyzer-" +
                Guid.NewGuid().ToString("N") + ".xlsx");
            try
            {
                var questions = new DataTable();
                questions.Columns.Add("题号", typeof(string));
                questions.Columns.Add("正确人数", typeof(int));
                questions.Columns.Add("错误人数", typeof(int));
                questions.Columns.Add("正确率", typeof(double));
                questions.Columns.Add("错误率", typeof(double));
                questions.Rows.Add("第1题", 46, 4, 0.92, 0.08);
                XlsxExporter.Export(path, questions, null, null, null);
                using (Package package = Package.Open(path, FileMode.Open, FileAccess.Read))
                {
                    if (!package.PartExists(PackUriHelper.CreatePartUri(
                        new Uri("xl/workbook.xml", UriKind.Relative))))
                    {
                        return 11;
                    }
                    for (int index = 1; index <= 4; index++)
                    {
                        Uri part = PackUriHelper.CreatePartUri(new Uri(
                            "xl/worksheets/sheet" + index + ".xml",
                            UriKind.Relative));
                        if (!package.PartExists(part))
                        {
                            return 12 + index;
                        }
                    }
                }
                return 0;
            }
            finally
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
        }
    }
}
'@
        [IO.File]::WriteAllText(
            $smokeSource,
            $smokeCode,
            (New-Object Text.UTF8Encoding($true)))
        $testSources = @($applicationSources) + @($smokeSource)
        $testPath = Join-Path $objectRoot "BuildSmokeTests.exe"
        $testArguments = New-CompilerArguments `
            "exe" `
            $testPath `
            $testSources `
            $applicationReferences.ToArray() `
            "ExerciseMarkAnalyzer.BuildSmokeTests"
        Invoke-CSharpCompiler $csc $testArguments "tests.rsp"
        & $testPath
        if ($LASTEXITCODE -ne 0) {
            throw "Built-in smoke test failed (exit code $LASTEXITCODE)."
        }
        Write-Host "XLSX smoke test passed."
    }
}

if ($buildPackage) {
    Write-Host "Compiling self-contained per-user installer..."
    $installerReferenceNames = @(
        "mscorlib.dll",
        "System.dll",
        "System.Core.dll",
        "System.Drawing.dll",
        "System.Windows.Forms.dll"
    )
    $installerReferences = New-Object Collections.Generic.List[string]
    foreach ($name in $installerReferenceNames) {
        $reference = Find-ReferenceFile $name $frameworkReferences
        if ($null -eq $reference) {
            throw "Required installer reference not found: $name"
        }
        $installerReferences.Add($reference)
    }

    $installerArguments = New-CompilerArguments `
        "winexe" `
        $installerPath `
        @($installerSource) `
        $installerReferences.ToArray() `
        "ExerciseMarkAnalyzer.Installer.Program"
    $installerArguments = @($installerArguments) + @(
        "/resource:" + $applicationPath +
            ",ExerciseMarkAnalyzer.Payload.ExerciseMarkAnalyzer.exe,private"
    )
    Invoke-CSharpCompiler $csc $installerArguments "installer.rsp"
}

Write-Host ""
Write-Host "Build completed."
Write-Host ("Application: " + $applicationPath)
if ($buildPackage) {
    Write-Host ("Installer:   " + $installerPath)
}
