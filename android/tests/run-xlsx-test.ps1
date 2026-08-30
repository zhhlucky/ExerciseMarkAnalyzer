$ErrorActionPreference = 'Stop'

$toolRoot = 'D:\AndroidBuildTools'
$jdk = Get-ChildItem -LiteralPath (Join-Path $toolRoot 'jdk') -Directory | Select-Object -First 1
if ($null -eq $jdk) { throw 'JDK was not found.' }
$java = Join-Path $jdk.FullName 'bin\java.exe'
$javac = Join-Path $jdk.FullName 'bin\javac.exe'
$androidJar = Join-Path $toolRoot 'android-sdk\platforms\android-35\android.jar'
$appClasses = Join-Path $toolRoot 'staging\ExerciseMarkAnalyzer\.build\classes'
$testRoot = Join-Path $toolRoot 'host-xlsx'
$testSourceRoot = Join-Path $testRoot 'src\com\exercisemark\mobile\tests'
$testClasses = Join-Path $testRoot 'classes'
$outputXlsx = Join-Path $testRoot 'export-smoke.xlsx'

if (Test-Path -LiteralPath $testRoot) {
    Remove-Item -LiteralPath $testRoot -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $testSourceRoot, $testClasses | Out-Null
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'HostXlsxSmoke.java') -Destination (Join-Path $testSourceRoot 'HostXlsxSmoke.java')

$classPath = $appClasses + [System.IO.Path]::PathSeparator + $androidJar
& $javac -encoding UTF-8 --release 8 -classpath $classPath -d $testClasses (Join-Path $testSourceRoot 'HostXlsxSmoke.java')
if ($LASTEXITCODE -ne 0) { throw 'XLSX test compilation failed.' }

$runtimeClassPath = $testClasses + [System.IO.Path]::PathSeparator + $appClasses + [System.IO.Path]::PathSeparator + $androidJar
& $java -classpath $runtimeClassPath com.exercisemark.mobile.tests.HostXlsxSmoke $outputXlsx
if ($LASTEXITCODE -ne 0) { throw 'XLSX generation failed.' }
