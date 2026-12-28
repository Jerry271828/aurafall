# Makes computer-made speech for the speech tests with Windows' own voices, and fetches the model they need.
# Windows PowerShell 5, which has System.Speech. Never recordings of people.
param([string]$Samples, [string]$Models)
$ErrorActionPreference = 'Stop'

$sentences = @(
  'Open Notepad and write a shopping list with milk, bread and cheese.',
  'What is on my screen right now?',
  'Send a message to Sam saying I will be ten minutes late.',
  'Scroll down a little and click on the second result.',
  'Put the browser on the left half of the screen.',
  'Close this window.',
  'Stop.'
)
Add-Type -AssemblyName System.Speech
New-Item -ItemType Directory -Force $Samples | Out-Null
$voices = (New-Object System.Speech.Synthesis.SpeechSynthesizer).GetInstalledVoices() | Where-Object { $_.Enabled -and $_.VoiceInfo.Culture.Name -like 'en-*' } | ForEach-Object { $_.VoiceInfo.Name }
"Voices: $($voices -join ', ')"
if (-not $voices) { throw 'This machine has no English voice.' }
$format = New-Object System.Speech.AudioFormat.SpeechAudioFormatInfo(16000, [System.Speech.AudioFormat.AudioBitsPerSample]::Sixteen, [System.Speech.AudioFormat.AudioChannel]::Mono)
$n = 0
foreach ($voice in $voices) {
  foreach ($sentence in $sentences) {
    $n++
    $speaker = New-Object System.Speech.Synthesis.SpeechSynthesizer
    $speaker.SelectVoice($voice)
    $speaker.SetOutputToWaveFile((Join-Path $Samples "s$n.wav"), $format)
    $speaker.Speak($sentence)
    $speaker.Dispose()
    Set-Content -Encoding UTF8 (Join-Path $Samples "s$n.txt") $sentence
  }
}
"$n samples"

# The models, checked as the app checks them. Kept between runs by the cache.
$folder = Join-Path $Models 'moonshine-base-en'
New-Item -ItemType Directory -Force $folder | Out-Null
$source = 'https://huggingface.co/csukuangfj/sherpa-onnx-moonshine-base-en-int8/resolve/052b0798ad1bf046a140fdd4efcd9426530fa3f5/'
$files = @{
  'preprocess.onnx' = 'ffa630d395c5ccf76f5d4954be5b882df76aaf6491519ec01fd82ea7a3819fb2'
  'encode.int8.onnx' = '7e38770f776f2e5583a53b052936005df2ba5c833d7e09c2a5fd796b94bf73e2'
  'uncached_decode.int8.onnx' = 'c01f4b35093bcac20d352d23a75a539e772964579f9d024a90e5e6f09cae9987'
  'cached_decode.int8.onnx' = '2db74e51cedf64a8b1be3c8192e0bb5e4923af0e90bd9e87f8e8771873f8ea03'
  'tokens.txt' = '1165c2aeb9f72f457a83be2d459a09054f27490acd9b41bd43794dfd25e296ea'
}
function Fetch($folder, $source, $files) {
  New-Item -ItemType Directory -Force $folder | Out-Null
  foreach ($name in $files.Keys) {
    $path = Join-Path $folder $name
    if (-not (Test-Path $path)) { curl.exe -sfL -o $path ($source + $name); if ($LASTEXITCODE) { throw "Download of $name failed." } }
    if ((Get-FileHash -Algorithm SHA256 $path).Hash.ToLower() -ne $files[$name]) { Remove-Item $path; throw "$name isn't the right file." }
  }
}
Fetch $folder $source $files
Fetch (Join-Path $Models 'kokoro-en') 'https://huggingface.co/csukuangfj/kokoro-int8-multi-lang-v1_0/resolve/d384ef19c482b7ada4a247f3441a652c9c3a7c87/' @{
  'lexicon-us-en.txt' = '7daaab53a181be9885b853a8582bf1838186317e5dadacbcef9c426d6fa0da14'
  'model.int8.onnx' = '6bd8278f9da7ef00b4efba1478b05a8d284187dc3de441685ffe23e96c13ec61'
  'tokens.txt' = '6ebb6bb288f20f3ae8d004d3c2ca27697da27c037d75e81a60e2a6a663f95425'
  'voices.bin' = '1c5a5b983d3d50d8586d437a51f3faa2da7919ce76a013c081e65671a3447c29'
}
'Models ready.'
