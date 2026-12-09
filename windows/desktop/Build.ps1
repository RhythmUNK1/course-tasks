$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319'
$references = @(
    'System.dll'
    'System.Core.dll'
    'System.Xaml.dll'
    'System.Drawing.dll'
    'System.Windows.Forms.dll'
    'System.Web.Extensions.dll'
    'Microsoft.CSharp.dll'
    'WPF/WindowsBase.dll'
    'WPF/PresentationCore.dll'
    'WPF/PresentationFramework.dll'
) | ForEach-Object { '/reference:' + (Join-Path $framework $_) }
$sources = @(Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs' | ForEach-Object FullName)
$output = Join-Path (Split-Path $PSScriptRoot) 'CourseTaskPanel.exe'
$resources = @('Panel.xaml', 'Widget.xaml') | ForEach-Object {
    '/resource:' + (Join-Path $PSScriptRoot $_) + ',CourseTaskPanel.' + $_
}
$icon = '/win32icon:' + (Join-Path $PSScriptRoot 'app.ico')
& (Join-Path $framework 'csc.exe') /nologo /target:winexe /optimize+ /codepage:65001 "/out:$output" @resources $icon @references @sources
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
Get-Item -LiteralPath $output
