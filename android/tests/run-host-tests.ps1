$ErrorActionPreference = 'Stop'

$projectRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$toolRoot = 'D:\AndroidBuildTools'
$jdk = Get-ChildItem -LiteralPath (Join-Path $toolRoot 'jdk') -Directory | Select-Object -First 1
if ($null -eq $jdk) { throw 'JDK was not found.' }
$java = Join-Path $jdk.FullName 'bin\java.exe'
$javac = Join-Path $jdk.FullName 'bin\javac.exe'
$androidJar = Join-Path $toolRoot 'android-sdk\platforms\android-35\android.jar'
$appClasses = Join-Path $toolRoot 'staging\ExerciseMarkAnalyzer\.build\classes'
$testRoot = Join-Path $toolRoot 'host-tests'
$testSourceRoot = Join-Path $testRoot 'src\com\exercisemark\mobile\tests'
$testClasses = Join-Path $testRoot 'classes'

if (Test-Path -LiteralPath $testRoot) {
    Remove-Item -LiteralPath $testRoot -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $testSourceRoot, $testClasses | Out-Null
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'HostVisionSmoke.java') -Destination (Join-Path $testSourceRoot 'HostVisionSmoke.java')

$classPath = $appClasses + [System.IO.Path]::PathSeparator + $androidJar
& $javac -encoding UTF-8 --release 8 -classpath $classPath -d $testClasses (Join-Path $testSourceRoot 'HostVisionSmoke.java')
if ($LASTEXITCODE -ne 0) { throw 'Host test compilation failed.' }

$runtimeClassPath = $testClasses + [System.IO.Path]::PathSeparator + $appClasses + [System.IO.Path]::PathSeparator + $androidJar
& $java -Xmx768m -classpath $runtimeClassPath com.exercisemark.mobile.tests.HostVisionSmoke @args
if ($LASTEXITCODE -ne 0) { throw 'Host vision smoke test failed.' }
