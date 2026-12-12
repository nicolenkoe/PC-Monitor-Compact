param([string]$Destination = 'work\PC-Monitor-Compact-test.exe', [switch]$Personal, [switch]$DebugBuild)
$ErrorActionPreference = 'Stop'
$csc = 'C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe'
$wpf = 'C:\Windows\Microsoft.NET\Framework\v4.0.30319\WPF'
$personalOption = @(if ($Personal) { '/define:PERSONAL_CURSOR_WFP' })
$helperDir = 'work'
$compileOptions = @('/optimize+')
if ($DebugBuild) {
    $helperDir = Split-Path -Parent $Destination
    if (!$helperDir) { throw 'Set -Destination to an EXE path in the debug staging folder.' }
    New-Item -ItemType Directory -Force $helperDir | Out-Null
    $helperDir = (Resolve-Path -LiteralPath $helperDir).Path
    $compileOptions = @('/optimize-', '/debug:full', '/define:PCMONITOR_DEBUG')
}
$translator = Join-Path $helperDir 'ScreenTranslator.dll'
$bootstrap = Join-Path $helperDir 'TranslatorBootstrap.dll'
$patcher = Join-Path $helperDir 'PatchTranslator.exe'
$uiQuery = Join-Path $helperDir 'UiQuery.exe'
& $csc /nologo /target:exe /codepage:65001 "/out:$uiQuery" "/reference:$wpf\UIAutomationClient.dll" "/reference:$wpf\UIAutomationTypes.dll" "/reference:$wpf\WindowsBase.dll" work\UiQuery.cs
if ($LASTEXITCODE) { exit $LASTEXITCODE }
$updateSource = Join-Path $helperDir 'UpdateSource.txt'
$updateUrl = 'https://api.github.com/repos/nicolenkoe/PC-Monitor-Compact/releases/latest'
[System.IO.File]::WriteAllText($updateSource, $updateUrl)
if ($DebugBuild) { Copy-Item -LiteralPath work\Mono.Cecil.dll -Destination $helperDir }
& $csc @personalOption @compileOptions /nologo /target:library /codepage:65001 "/out:$translator" /reference:Microsoft.CSharp.dll /reference:System.Web.Extensions.dll "/reference:$wpf\UIAutomationClient.dll" "/reference:$wpf\UIAutomationTypes.dll" "/reference:$wpf\WindowsBase.dll" /reference:work\audio-dependency\package\lib\net35\NAudio.dll /resource:work\audio-dependency\package\lib\net35\NAudio.dll,NAudio.dll /resource:work\Ocr.ps1,Ocr.ps1 /resource:work\Translate.py,Translate.py /resource:work\ModelCatalog.txt,ModelCatalog.txt "/resource:$updateSource,UpdateSource.txt" "/resource:$uiQuery,UiQuery.exe" /resource:work\py3langid-0.4.0-py3-none-any.whl,detector.whl work\staging\PreviewTranslator.cs work\TranslationWindows.cs work\TranslationOverlay.cs work\LocalTranslation.cs work\FirstRunSetup.cs work\ScreenshotClipboard.cs work\CaptureCoordinates.cs work\staging\PreviewAppearance.cs work\DialogCapture.cs work\PasteInput.cs work\ScreenshotNotice.cs work\WindowsStartup.cs work\LocalUpdate.cs work\RepeatButton.cs work\TaskbarEdgeReveal.cs work\MenuOutsideClick.cs work\SingleMonitorInstance.cs work\TrayArtwork.cs work\MonitorPosition.cs work\WidgetHints.cs work\BionicDialogBounds.cs /resource:work\Silero.py,Silero.py work\MetricArtwork.cs work\SileroVoice.cs work\WidgetUiCoordinates.cs work\WidgetWindowBounds.cs work\WidgetGeometryTrace.cs work\NetworkTraffic.cs work\SelectedText.cs work\OutsideQuery.cs work\ScrollScreenshotStitcher.cs work\ScrollScreenshotSession.cs work\RegionVideo.cs work\VideoAudio.cs work\LastVideoRecording.cs
if ($LASTEXITCODE) { exit $LASTEXITCODE }
& $csc /nologo /target:library @compileOptions "/out:$bootstrap" work\TranslatorBootstrap.cs
if ($LASTEXITCODE) { exit $LASTEXITCODE }
& $csc /nologo /reference:work\Mono.Cecil.dll "/out:$patcher" work\Build.cs
if ($LASTEXITCODE) { exit $LASTEXITCODE }
& (Resolve-Path -LiteralPath $patcher) work\previous-releases\PC-Monitor-Compact-v1.2.exe $bootstrap $Destination $translator
exit $LASTEXITCODE
