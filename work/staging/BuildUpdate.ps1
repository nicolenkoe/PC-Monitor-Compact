param([string]$Destination = 'work\PC-Monitor-Compact-test.exe')
$ErrorActionPreference = 'Stop'
$csc = 'C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe'
$wpf = 'C:\Windows\Microsoft.NET\Framework\v4.0.30319\WPF'
(Resolve-Path outputs).Path | Set-Content work\UpdateSource.txt -Encoding UTF8
& $csc /nologo /target:library /optimize+ /codepage:65001 /out:work\ScreenTranslator.dll /reference:Microsoft.CSharp.dll "/reference:$wpf\UIAutomationClient.dll" "/reference:$wpf\UIAutomationTypes.dll" "/reference:$wpf\WindowsBase.dll" /resource:work\Ocr.ps1,Ocr.ps1 /resource:work\Translate.py,Translate.py /resource:work\ModelCatalog.txt,ModelCatalog.txt /resource:work\UpdateSource.txt,UpdateSource.txt /resource:work\py3langid-0.4.0-py3-none-any.whl,detector.whl work\staging\ScreenTranslator.cs work\staging\TranslationWindows.cs work\LocalTranslation.cs work\ScreenshotClipboard.cs work\CaptureCoordinates.cs work\staging\MonitorAppearance.cs work\DialogCapture.cs work\PasteInput.cs work\ScreenshotNotice.cs work\WindowsStartup.cs work\staging\LocalUpdate.cs work\RepeatButton.cs work\TaskbarEdgeReveal.cs work\MenuOutsideClick.cs work\SingleMonitorInstance.cs work\TrayArtwork.cs work\MonitorPosition.cs work\WidgetHints.cs work\BionicDialogBounds.cs /resource:work\Silero.py,Silero.py work\MetricArtwork.cs work\SileroVoice.cs work\WidgetUiCoordinates.cs work\WidgetWindowBounds.cs work\NetworkTraffic.cs work\SelectedText.cs work\ScrollScreenshotStitcher.cs work\ScrollScreenshotSession.cs work\staging\RegionVideo.cs
if ($LASTEXITCODE) { exit $LASTEXITCODE }
& $csc /nologo /target:library /optimize+ /out:work\TranslatorBootstrap.dll work\TranslatorBootstrap.cs
if ($LASTEXITCODE) { exit $LASTEXITCODE }
& $csc /nologo /reference:work\Mono.Cecil.dll /out:work\PatchTranslator.exe work\Build.cs
if ($LASTEXITCODE) { exit $LASTEXITCODE }
& .\work\PatchTranslator.exe work\previous-releases\PC-Monitor-Compact-v1.2.exe work\TranslatorBootstrap.dll $Destination work\ScreenTranslator.dll
exit $LASTEXITCODE
