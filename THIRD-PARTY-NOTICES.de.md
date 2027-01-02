[English](THIRD-PARTY-NOTICES.md) | Deutsch

# Hinweise zu Drittkomponenten

Jotter steht unter der GNU General Public License, Version 3 oder (nach Ihrer Wahl) jeder späteren Version (siehe `LICENSE`). Es verwendet die unten genannten Komponenten. Alle stehen unter Lizenzen, die mit GPL-3.0-or-later kompatibel sind. Diese Datei dient nur zur Information und ist keine Rechtsberatung. Maßgeblich ist die englische Fassung.

## Mit Jotter ausgelieferte Bibliotheken

| Komponente | Lizenz | Link |
| --- | --- | --- |
| Whisper.net 1.9.6 | MIT | https://github.com/sandrohanea/whisper.net |
| Whisper.net.Runtime, Whisper.net.Runtime.Vulkan (1.9.0), Whisper.net.Runtime.Parakeet und Whisper.net.Runtime.Parakeet.Vulkan (native whisper.cpp-/ggml-Builds, Windows und Linux x64, CPU und Vulkan) | MIT | https://github.com/sandrohanea/whisper.net |
| whisper.cpp / ggml (in den obigen Runtimes enthalten) | MIT | https://github.com/ggml-org/whisper.cpp |
| LLamaSharp 0.25.0 | MIT | https://github.com/SciSharp/LLamaSharp |
| LLamaSharp.Backend.Cpu und LLamaSharp.Backend.Vulkan (native llama.cpp-Builds) | MIT | https://github.com/SciSharp/LLamaSharp |
| llama.cpp / ggml (in den obigen Backends enthalten) | MIT | https://github.com/ggml-org/llama.cpp |
| NAudio 2.2.1 | MIT | https://github.com/naudio/NAudio |
| System.Security.Cryptography.ProtectedData 8.0.0 | MIT | https://github.com/dotnet/runtime |
| Microsoft.VisualBasic 10.3.0 | MIT | https://github.com/dotnet/runtime |
| Avalonia 12.2.2 (Linux-App: Avalonia, Avalonia.Desktop, Avalonia.Themes.Simple und die Pakete, die sie mitbringen) | MIT | https://github.com/AvaloniaUI/Avalonia |
| MicroCom.Runtime 0.11.7 (Linux-App) | MIT | https://github.com/kekekeks/MicroCom |
| SkiaSharp 3.119.4 und HarfBuzzSharp 8.3.1.3, mit Skia (BSD-3-Clause) und HarfBuzz (MIT) (Linux-App) | MIT | https://github.com/mono/SkiaSharp |
| Tmds.DBus.Protocol 0.94.1 (Linux-App) | MIT | https://github.com/tmds/Tmds.DBus |
| „Jotter UI“ (Schrift der Linux-App): Selawik von Microsoft, umbenannt und verändert, wie es die Lizenz verlangt, erzeugt mit `Jotter.App.Linux/Fonts/make-jotter-ui.py` | SIL Open Font License 1.1 (`Jotter.App.Linux/Fonts/OFL-Selawik.txt`) | https://github.com/microsoft/Selawik |
| Newsreader (Schrift für Titel und Transkripte; statische Instanzen "Newsreader Text" und "Newsreader Display", in den Apps für Windows, Linux, Android und Wear OS) | SIL Open Font License 1.1 (`Jotter.App/Fonts/OFL.txt`) | https://github.com/productiontype/Newsreader |
| Probeaufnahme des Benchmarks (Windows und Linux, `Jotter.Local/Assets/benchmark-de.wav`): drei deutsche Aufnahmen aus dem Datensatz FLEURS von Google (Conneau et al., 2022), aneinandergehängt und in der Lautstärke angepasst | CC BY 4.0 (https://creativecommons.org/licenses/by/4.0/) | https://huggingface.co/datasets/google/fleurs |

Nur Build- und Test-Werkzeuge (nicht ausgeliefert): xunit (Apache-2.0), Microsoft.NET.Test.Sdk (MIT), coverlet (MIT). Der Installer wird mit Inno Setup gebaut (kostenlos, freizügige Lizenz); der Setup-Code von Inno Setup ist Teil des Installers, siehe https://jrsoftware.org/files/is/license.txt.

Die MIT-lizenzierten Komponenten behalten ihre Copyright-Hinweise; ihre vollständigen Lizenztexte sind in den jeweiligen NuGet-Paketen und in den oben verlinkten Upstream-Repositories enthalten.

## Bibliotheken und Modell der Android-App

| Komponente | Lizenz | Link |
| --- | --- | --- |
| sherpa-onnx 2.0.4 (Spracherkennung auf dem Handy) | Apache-2.0 | https://github.com/k2-fsa/sherpa-onnx |
| ONNX Runtime (in sherpa-onnx enthalten) | MIT | https://github.com/microsoft/onnxruntime |
| NVIDIA Parakeet TDT 0.6b v3 von NVIDIA, int8-ONNX-Konvertierung des sherpa-onnx-Projekts (wird zur Laufzeit heruntergeladen, nicht mit Jotter ausgeliefert) | CC BY 4.0 | https://huggingface.co/nvidia/parakeet-tdt-0.6b-v3 |

## Vulkan

Die GPU-Builds von whisper.cpp und llama.cpp (`ggml-vulkan*.dll`) nutzen den Vulkan-Loader (`vulkan-1.dll`), der mit dem Grafiktreiber kommt. Jotter liefert ihn nicht mit. Unter Linux sind das `libggml-vulkan*.so` und `libvulkan.so.1`.

## Unter Linux genutzt, nicht ausgeliefert

Die Linux-App startet FFmpeg (`ffmpeg`, `ffprobe`) als eigenes Programm und lädt die PulseAudio-Client-Bibliothek (`libpulse.so.0`, LGPL-2.1-or-later). Beides kommt von der Distribution.

## KI-Modelle (zur Laufzeit heruntergeladen, nicht mit Jotter ausgeliefert)

Jotter lädt diese Modelle auf Wunsch der Nutzerin oder des Nutzers von Hugging Face herunter. Sie sind nicht Teil von Jotters Quellcode oder Installer, und jedes bleibt unter seiner eigenen Lizenz.

| Modell | Lizenz | Link |
| --- | --- | --- |
| OpenAI-Whisper-Modelle (ggml-Konvertierungen von whisper.cpp) | MIT | https://huggingface.co/ggerganov/whisper.cpp |
| NVIDIA Parakeet TDT 0.6B v3 (von ggml.ai nach ggml konvertiert und auf 8 Bit quantisiert, https://huggingface.co/ggml-org/parakeet-GGUF) | CC BY 4.0 (https://creativecommons.org/licenses/by/4.0/) | https://huggingface.co/nvidia/parakeet-tdt-0.6b-v3 |
| Qwen2.5-3B-Instruct (GGUF) | Qwen Research License (nicht Apache-2.0; kommerzielle Nutzung braucht eine gesonderte Lizenz von Alibaba Cloud) | https://huggingface.co/Qwen/Qwen2.5-3B-Instruct |
