$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Runtime.WindowsRuntime
$null = [Windows.Media.SpeechSynthesis.SpeechSynthesizer, Windows.Media.SpeechSynthesis, ContentType=WindowsRuntime]
$null = [Windows.Media.SpeechSynthesis.SpeechSynthesisStream, Windows.Media.SpeechSynthesis, ContentType=WindowsRuntime]
$voice = [Windows.Media.SpeechSynthesis.SpeechSynthesizer]::AllVoices |
    Where-Object { $_.Language -eq 'ru' -or $_.Language -like 'ru-*' } |
    Select-Object -First 1
if (!$voice) {
    [Console]::Error.WriteLine('SPEECH_RU_MISSING')
    exit 2
}
$speech = New-Object Windows.Media.SpeechSynthesis.SpeechSynthesizer
$speech.Voice = $voice
$text = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String([Console]::ReadLine()))
$converter = [System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {
    $_.Name -eq 'AsTask' -and $_.IsGenericMethodDefinition -and
    $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1'
} | Select-Object -First 1
try {
    $operation = $speech.SynthesizeTextToStreamAsync($text)
    $task = $converter.MakeGenericMethod([Windows.Media.SpeechSynthesis.SpeechSynthesisStream]).Invoke($null, @($operation))
    $audio = $task.GetAwaiter().GetResult()
    try {
        $stream = [System.IO.WindowsRuntimeStreamExtensions]::AsStreamForRead($audio)
        $buffer = New-Object IO.MemoryStream
        $stream.CopyTo($buffer)
        [Console]::WriteLine([Convert]::ToBase64String($buffer.ToArray()))
    }
    finally { $audio.Dispose() }
}
finally { $speech.Dispose() }
