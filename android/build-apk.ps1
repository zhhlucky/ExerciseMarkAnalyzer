param(
    [string]$SdkRoot = '',
    [string]$JavaHome = '',
    [string]$ToolRoot = ''
)

$ErrorActionPreference = 'Stop'

$projectRoot = [System.IO.Path]::GetFullPath($PSScriptRoot)
if ([string]::IsNullOrWhiteSpace($ToolRoot)) {
    $localData = [Environment]::GetFolderPath('LocalApplicationData')
    if ([string]::IsNullOrWhiteSpace($localData)) {
        throw 'Local application data directory was not found. Pass -ToolRoot explicitly.'
    }
    $ToolRoot = Join-Path $localData 'ExerciseMarkAnalyzer\AndroidBuildTools'
}
$toolRoot = [System.IO.Path]::GetFullPath($ToolRoot)
if ([string]::IsNullOrWhiteSpace($SdkRoot)) {
    $SdkRoot = Join-Path $toolRoot 'android-sdk'
}
if ([string]::IsNullOrWhiteSpace($JavaHome)) {
    $jdk = Get-ChildItem -LiteralPath (Join-Path $toolRoot 'jdk') -Directory | Select-Object -First 1
    if ($null -eq $jdk) { throw 'JDK was not found.' }
    $JavaHome = $jdk.FullName
}

$stagingRoot = [System.IO.Path]::GetFullPath((Join-Path $toolRoot 'staging\ExerciseMarkAnalyzer'))
$buildRoot = [System.IO.Path]::GetFullPath((Join-Path $stagingRoot '.build'))
$distRoot = Join-Path $projectRoot 'dist'
$sharedDistRoot = [System.IO.Path]::GetFullPath((Join-Path $projectRoot '..\dist'))

if (-not $buildRoot.StartsWith($toolRoot + [System.IO.Path]::DirectorySeparatorChar, [System.StringComparison]::OrdinalIgnoreCase)) {
    throw 'Unsafe build directory.'
}

$androidJar = Join-Path $SdkRoot 'platforms\android-35\android.jar'
$buildTools = Join-Path $SdkRoot 'build-tools\35.0.0'
$aapt2 = Join-Path $buildTools 'aapt2.exe'
$d8 = Join-Path $buildTools 'd8.bat'
$zipalign = Join-Path $buildTools 'zipalign.exe'
$apksigner = Join-Path $buildTools 'apksigner.bat'
$javac = Join-Path $JavaHome 'bin\javac.exe'
$jar = Join-Path $JavaHome 'bin\jar.exe'
$keytool = Join-Path $JavaHome 'bin\keytool.exe'
$env:JAVA_HOME = $JavaHome

@($androidJar, $aapt2, $d8, $zipalign, $apksigner, $javac, $jar, $keytool) | ForEach-Object {
    if (-not (Test-Path -LiteralPath $_)) { throw "Missing build tool: $_" }
}

if (Test-Path -LiteralPath $stagingRoot) {
    Remove-Item -LiteralPath $stagingRoot -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $stagingRoot, $buildRoot, $distRoot, $sharedDistRoot | Out-Null
Copy-Item -LiteralPath (Join-Path $projectRoot 'AndroidManifest.xml') -Destination (Join-Path $stagingRoot 'AndroidManifest.xml') -Force
Copy-Item -LiteralPath (Join-Path $projectRoot 'res') -Destination (Join-Path $stagingRoot 'res') -Recurse
Copy-Item -LiteralPath (Join-Path $projectRoot 'src') -Destination (Join-Path $stagingRoot 'src') -Recurse

$compiledResources = Join-Path $buildRoot 'compiled-res.zip'
$resourceApk = Join-Path $buildRoot 'resources.ap_'
$generatedRoot = Join-Path $buildRoot 'generated'
$classesRoot = Join-Path $buildRoot 'classes'
$dexRoot = Join-Path $buildRoot 'dex'
New-Item -ItemType Directory -Force -Path $generatedRoot, $classesRoot, $dexRoot | Out-Null

& $aapt2 compile --dir (Join-Path $stagingRoot 'res') -o $compiledResources
if ($LASTEXITCODE -ne 0) { throw 'Android resource compilation failed.' }

& $aapt2 link `
    -o $resourceApk `
    --manifest (Join-Path $stagingRoot 'AndroidManifest.xml') `
    -I $androidJar `
    --java $generatedRoot `
    --min-sdk-version 26 `
    --target-sdk-version 35 `
    --version-code 1 `
    --version-name '1.0.0' `
    --auto-add-overlay `
    $compiledResources
if ($LASTEXITCODE -ne 0) { throw 'Android resource linking failed.' }

$sourceFiles = @(
    Get-ChildItem -LiteralPath (Join-Path $stagingRoot 'src') -Filter '*.java' -Recurse | Select-Object -ExpandProperty FullName
    Get-ChildItem -LiteralPath $generatedRoot -Filter '*.java' -Recurse | Select-Object -ExpandProperty FullName
)
& $javac -encoding UTF-8 --release 8 -Xlint:deprecation -classpath $androidJar -d $classesRoot $sourceFiles
if ($LASTEXITCODE -ne 0) { throw 'Java compilation failed.' }

$classesJar = Join-Path $buildRoot 'classes.jar'
& $jar cf $classesJar -C $classesRoot .
if ($LASTEXITCODE -ne 0) { throw 'classes.jar creation failed.' }

& $d8 --min-api 26 --lib $androidJar --output $dexRoot $classesJar
if ($LASTEXITCODE -ne 0) { throw 'DEX conversion failed.' }

$unsignedApk = Join-Path $buildRoot 'unsigned.apk'
Copy-Item -LiteralPath $resourceApk -Destination $unsignedApk -Force
& $jar uf $unsignedApk -C $dexRoot classes.dex
if ($LASTEXITCODE -ne 0) { throw 'APK assembly failed.' }

$alignedApk = Join-Path $buildRoot 'aligned.apk'
& $zipalign -f 4 $unsignedApk $alignedApk
if ($LASTEXITCODE -ne 0) { throw 'APK alignment failed.' }

$releaseKeyStore = $env:EXERCISEMARK_KEYSTORE
$releaseKeyAlias = $env:EXERCISEMARK_KEY_ALIAS
$releaseStorePassword = $env:EXERCISEMARK_STORE_PASSWORD
$releaseKeyPassword = $env:EXERCISEMARK_KEY_PASSWORD
$releaseValues = @(
    $releaseKeyStore,
    $releaseKeyAlias,
    $releaseStorePassword,
    $releaseKeyPassword
)
$hasAnyReleaseValue = @(
    $releaseValues | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }
).Count -gt 0
$hasAllReleaseValues = @(
    $releaseValues | Where-Object { [string]::IsNullOrWhiteSpace($_) }
).Count -eq 0

if ($hasAnyReleaseValue -and -not $hasAllReleaseValues) {
    throw 'Release signing requires EXERCISEMARK_KEYSTORE, EXERCISEMARK_KEY_ALIAS, EXERCISEMARK_STORE_PASSWORD, and EXERCISEMARK_KEY_PASSWORD.'
}

if ($hasAllReleaseValues) {
    $keyStore = [System.IO.Path]::GetFullPath($releaseKeyStore)
    if (-not (Test-Path -LiteralPath $keyStore -PathType Leaf)) {
        throw "Release keystore was not found: $keyStore"
    }
    $keyAlias = $releaseKeyAlias
    $storePasswordArgument = 'env:EXERCISEMARK_STORE_PASSWORD'
    $keyPasswordArgument = 'env:EXERCISEMARK_KEY_PASSWORD'
    Write-Host 'Signing: release keystore from EXERCISEMARK_KEYSTORE'
}
else {
    $signingRoot = Join-Path $toolRoot 'signing'
    $keyStore = Join-Path $signingRoot 'debug.keystore'
    $keyAlias = 'androiddebugkey'
    $storePasswordArgument = 'pass:android'
    $keyPasswordArgument = 'pass:android'
    New-Item -ItemType Directory -Force -Path $signingRoot | Out-Null
    if (-not (Test-Path -LiteralPath $keyStore)) {
        & $keytool -genkeypair -noprompt -keystore $keyStore -storepass 'android' -keypass 'android' -alias $keyAlias -keyalg RSA -keysize 2048 -validity 10000 -dname 'CN=Android Debug,O=Exercise Mark Analyzer,C=CN'
        if ($LASTEXITCODE -ne 0) { throw 'Local development signing key creation failed.' }
    }
    Write-Warning 'No release signing environment was supplied; using a local development key.'
}

$stagedApk = Join-Path $stagingRoot 'ExerciseMarkAnalyzer-Android.apk'
& $apksigner sign --ks $keyStore --ks-key-alias $keyAlias --ks-pass $storePasswordArgument --key-pass $keyPasswordArgument --out $stagedApk $alignedApk
if ($LASTEXITCODE -ne 0) { throw 'APK signing failed.' }

& $zipalign -c -v 4 $stagedApk | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'APK alignment verification failed.' }
& $apksigner verify --verbose --print-certs $stagedApk
if ($LASTEXITCODE -ne 0) { throw 'APK signature verification failed.' }

$finalApk = Join-Path $distRoot 'ExerciseMarkAnalyzer-Android.apk'
Copy-Item -LiteralPath $stagedApk -Destination $finalApk -Force
$sharedApk = Join-Path $sharedDistRoot 'ExerciseMarkAnalyzer-Android.apk'
Copy-Item -LiteralPath $finalApk -Destination $sharedApk -Force
$cnAppName = -join (@(0x7EC3,0x4E60,0x6279,0x6539,0x7EDF,0x8BA1) | ForEach-Object { [char]$_ })
$cnAndroid = -join (@(0x5B89,0x5353,0x7248) | ForEach-Object { [char]$_ })
$cnFileName = $cnAppName + '-' + $cnAndroid + '.apk'
Copy-Item -LiteralPath $finalApk -Destination (Join-Path $distRoot $cnFileName) -Force
Copy-Item -LiteralPath $finalApk -Destination (Join-Path $sharedDistRoot $cnFileName) -Force
$hash = (Get-FileHash -Algorithm SHA256 -LiteralPath $finalApk).Hash
$sizeMb = [Math]::Round((Get-Item -LiteralPath $finalApk).Length / 1MB, 2)
Write-Host "APK: $finalApk"
Write-Host "Size: $sizeMb MB"
Write-Host "SHA-256: $hash"
