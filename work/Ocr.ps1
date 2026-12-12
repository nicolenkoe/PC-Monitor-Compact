$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
Add-Type -AssemblyName System.Runtime.WindowsRuntime
$null = [Windows.Storage.Streams.InMemoryRandomAccessStream, Windows.Storage.Streams, ContentType=WindowsRuntime]
$null = [Windows.Storage.Streams.DataWriter, Windows.Storage.Streams, ContentType=WindowsRuntime]
$null = [Windows.Graphics.Imaging.BitmapDecoder, Windows.Graphics.Imaging, ContentType=WindowsRuntime]
$null = [Windows.Graphics.Imaging.SoftwareBitmap, Windows.Graphics.Imaging, ContentType=WindowsRuntime]
$null = [Windows.Media.Ocr.OcrEngine, Windows.Media.Ocr, ContentType=WindowsRuntime]
$null = [Windows.Media.Ocr.OcrResult, Windows.Media.Ocr, ContentType=WindowsRuntime]

$converter = [System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {
    $_.Name -eq 'AsTask' -and $_.IsGenericMethodDefinition -and
    $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1'
} | Select-Object -First 1
function Await($operation, [Type]$resultType) {
    $task = $converter.MakeGenericMethod($resultType).Invoke($null, @($operation))
    $task.GetAwaiter().GetResult()
}

$languages = [Windows.Media.Ocr.OcrEngine]::AvailableRecognizerLanguages
$language = $languages |
    Where-Object { $_.LanguageTag -like 'en-*' -or $_.LanguageTag -eq 'en' } |
    Select-Object -First 1
$russian = $languages | Where-Object { $_.LanguageTag -like 'ru-*' -or $_.LanguageTag -eq 'ru' } |
    Select-Object -First 1
if (!$language) {
    [Console]::Error.WriteLine('OCR_EN_MISSING')
    exit 2
}
$stream = New-Object Windows.Storage.Streams.InMemoryRandomAccessStream
$writer = [Windows.Storage.Streams.DataWriter]::new($stream)
try {
    $writer.WriteBytes([Convert]::FromBase64String([Console]::ReadLine()))
    $includeLayout = [Console]::ReadLine() -eq 'layout'
    $null = Await ($writer.StoreAsync()) ([uint32])
    $null = $writer.DetachStream()
    $stream.Seek(0)
    $decoder = Await ([Windows.Graphics.Imaging.BitmapDecoder]::CreateAsync($stream)) ([Windows.Graphics.Imaging.BitmapDecoder])
    $bitmap = Await ($decoder.GetSoftwareBitmapAsync()) ([Windows.Graphics.Imaging.SoftwareBitmap])
    try {
        $engine = [Windows.Media.Ocr.OcrEngine]::TryCreateFromLanguage($language)
        $result = Await ($engine.RecognizeAsync($bitmap)) ([Windows.Media.Ocr.OcrResult])
        $layoutLines = $result.Lines
        $text = ($result.Lines | ForEach-Object { $_.Text }) -join "`n"
        if ($russian) {
            $ruEngine = [Windows.Media.Ocr.OcrEngine]::TryCreateFromLanguage($russian)
            $ruResult = Await ($ruEngine.RecognizeAsync($bitmap)) ([Windows.Media.Ocr.OcrResult])
            if ($ruResult.Text -match '\p{IsCyrillic}') {
                $layoutLines = $ruResult.Lines
                $englishWords = @{}
                foreach ($line in $result.Lines) {
                    foreach ($word in $line.Words) {
                        if (!$englishWords.ContainsKey($word.Text)) {
                            $englishWords[$word.Text] = [Collections.Generic.List[object]]::new()
                        }
                        $englishWords[$word.Text].Add($word)
                    }
                }
                $text = ($ruResult.Lines | ForEach-Object {
                    $words = foreach ($word in $_.Words) {
                        $token = $word.Text
                        if ($token -match '\p{IsCyrillic}') {
                            $latin = $token
                            $cyrillicLookalikes = 'АВЕКМНОРСТУХаеорсухп'
                            $latinLookalikes = 'ABEKMHOPCTYXaeopcyxn'
                            for ($i = 0; $i -lt $cyrillicLookalikes.Length; $i++) {
                                $latin = $latin.Replace($cyrillicLookalikes[$i], $latinLookalikes[$i])
                            }
                            if ($latin -cmatch '^([A-Z]{2,}|[A-Z][a-z]{2,})[.,!?:;]?$' -and
                                $englishWords.ContainsKey($latin)) {
                                $bounds = $word.BoundingRect
                                foreach ($candidate in $englishWords[$latin]) {
                                    $other = $candidate.BoundingRect
                                    if ($candidate.Text -ceq $latin -and
                                        [Math]::Abs($bounds.X - $other.X) -lt $bounds.Width / 2 -and
                                        [Math]::Abs($bounds.Y - $other.Y) -lt $bounds.Height / 2) {
                                        $token = $candidate.Text
                                        break
                                    }
                                }
                            }
                        }
                        $token
                    }
                    $words -join ' '
                }) -join "`n"
            }
        }
        if ($includeLayout) {
            $recognizedLines = @($text -split '\r?\n')
            $layoutItems = @($layoutLines)
            $layoutRows = New-Object System.Collections.Generic.List[string]
            for ($lineIndex = 0; $lineIndex -lt $layoutItems.Length; $lineIndex++) {
                $line = $layoutItems[$lineIndex]
                $lineWords = @($line.Words)
                if ($lineWords.Length -eq 0) { continue }
                $left = [double]::PositiveInfinity; $top = $left
                $right = 0.0; $bottom = 0.0
                foreach ($word in $lineWords) {
                    $rect = $word.BoundingRect
                    $left = [Math]::Min($left, $rect.X); $top = [Math]::Min($top, $rect.Y)
                    $right = [Math]::Max($right, $rect.X + $rect.Width)
                    $bottom = [Math]::Max($bottom, $rect.Y + $rect.Height)
                }
                $words = if ($lineIndex -lt $recognizedLines.Length) { [string]$recognizedLines[$lineIndex] } else { [string]$line.Text }
                $encoded = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($words))
                [void]$layoutRows.Add((@([Math]::Floor($left), [Math]::Floor($top), [Math]::Ceiling($right),
                    [Math]::Ceiling($bottom), $encoded) -join "`t"))
            }
            $text = $layoutRows -join "`n"
        }
        [Console]::WriteLine([Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($text)))
    }
    finally { $bitmap.Dispose() }
}
finally {
    $writer.Dispose()
    $stream.Dispose()
}
