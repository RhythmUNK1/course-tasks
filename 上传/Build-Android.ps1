param(
    [Parameter(Mandatory)][string]$Jdk,
    [Parameter(Mandatory)][string]$BuildTools,
    [Parameter(Mandatory)][string]$AndroidJar,
    [Parameter(Mandatory)][string]$BuildDirectory,
    [Parameter(Mandatory)][string]$Apk
)
$ErrorActionPreference = 'Stop'
function Invoke-Tool([string]$Executable, [string[]]$Arguments) {
    & $Executable @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$([IO.Path]::GetFileName($Executable)) failed ($LASTEXITCODE)" }
}
$java = Join-Path $Jdk 'bin/java.exe'
$javac = Join-Path $Jdk 'bin/javac.exe'
$jar = Join-Path $Jdk 'bin/jar.exe'
$keytool = Join-Path $Jdk 'bin/keytool.exe'
$aapt = Join-Path $BuildTools 'aapt2.exe'
$align = Join-Path $BuildTools 'zipalign.exe'
$d8 = Join-Path $BuildTools 'lib/d8.jar'
$signer = Join-Path $BuildTools 'lib/apksigner.jar'
$project = Join-Path $PSScriptRoot 'android'
$cache = (New-Item -ItemType Directory -Force -Path $BuildDirectory).FullName
$build = (New-Item -ItemType Directory -Path (Join-Path $cache ('build-' + [guid]::NewGuid().ToString('N')))).FullName
$generated = (New-Item -ItemType Directory -Force -Path (Join-Path $build 'generated')).FullName
$classes = (New-Item -ItemType Directory -Force -Path (Join-Path $build 'classes')).FullName
$dex = (New-Item -ItemType Directory -Force -Path (Join-Path $build 'dex')).FullName
$resources = Join-Path $build 'resources.zip'
$base = Join-Path $build 'resources.apk'
$bytecode = Join-Path $build 'classes.jar'
$aligned = Join-Path $build 'aligned.apk'
$key = Join-Path $cache 'course-tasks.p12'
$passwordFile = Join-Path $cache 'course-tasks.password'

Invoke-Tool $aapt @('compile', '--dir', (Join-Path $project 'res'), '-o', $resources)
Invoke-Tool $aapt @('link', '-I', $AndroidJar, '--manifest', (Join-Path $project 'AndroidManifest.xml'),
    '--java', $generated, '-o', $base, $resources)
$sources = @(Get-ChildItem -LiteralPath (Join-Path $project 'src'),$generated -Recurse -Filter '*.java' -File | ForEach-Object FullName)
Invoke-Tool $javac (@('--release', '8', '-encoding', 'UTF-8', '-classpath', $AndroidJar, '-d', $classes) + $sources)
Invoke-Tool $jar @('--create', '--file', $bytecode, '-C', $classes, '.')
Invoke-Tool $java @('-cp', $d8, 'com.android.tools.r8.D8', '--lib', $AndroidJar, '--min-api', '26', '--output', $dex, $bytecode)
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [IO.Compression.ZipFile]::Open($base, [IO.Compression.ZipArchiveMode]::Update)
try {
    foreach ($file in Get-ChildItem -LiteralPath $dex -File -Filter 'classes*.dex') {
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $file.FullName, $file.Name) | Out-Null
    }
} finally { $archive.Dispose() }
Invoke-Tool $align @('-f', '4', $base, $aligned)

if (-not (Test-Path -LiteralPath $key)) {
    $secret = [byte[]]::new(24)
    $random = [Security.Cryptography.RandomNumberGenerator]::Create()
    try { $random.GetBytes($secret) } finally { $random.Dispose() }
    [IO.File]::WriteAllText($passwordFile, [Convert]::ToBase64String($secret))
    Invoke-Tool $keytool @('-genkeypair', '-keystore', $key, '-storetype', 'PKCS12',
        '-alias', 'course-tasks', '-keyalg', 'RSA', '-keysize', '3072', '-validity', '10000',
        '-dname', 'CN=Course Task Panel', '-storepass:file', $passwordFile, '-keypass:file', $passwordFile)
}
$output = [IO.Path]::GetFullPath($Apk)
New-Item -ItemType Directory -Force -Path (Split-Path -Parent $output) | Out-Null
Invoke-Tool $java @('-jar', $signer, 'sign', '--ks', $key, '--ks-key-alias', 'course-tasks',
    '--ks-pass', ('file:' + $passwordFile), '--v4-signing-enabled', 'false', '--out', $output, $aligned)
Invoke-Tool $java @('-jar', $signer, 'verify', '--verbose', $output)
Invoke-Tool $align @('-c', '4', $output)
Get-Item -LiteralPath $output
