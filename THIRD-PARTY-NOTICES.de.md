[English](THIRD-PARTY-NOTICES.md) | Deutsch

# Hinweise zu Drittkomponenten

Jotter steht unter der GNU General Public License, Version 3 oder (nach Ihrer Wahl) jeder späteren Version (siehe `LICENSE`). Es verwendet die unten genannten Komponenten. Alle stehen unter Lizenzen, die mit GPL-3.0-or-later kompatibel sind. Diese Datei dient nur zur Information und ist keine Rechtsberatung. Maßgeblich ist die englische Fassung.

## Mit Jotter ausgelieferte Bibliotheken

| Komponente | Lizenz | Link |
| --- | --- | --- |
| Whisper.net 1.8.1 | MIT | https://github.com/sandrohanea/whisper.net |
| Whisper.net.Runtime und Whisper.net.Runtime.Cuda (native whisper.cpp-/ggml-Builds, Windows x64 CPU und CUDA) | MIT | https://github.com/sandrohanea/whisper.net |
| whisper.cpp / ggml (in den obigen Runtimes enthalten) | MIT | https://github.com/ggml-org/whisper.cpp |
| LLamaSharp 0.25.0 | MIT | https://github.com/SciSharp/LLamaSharp |
| LLamaSharp.Backend.Cpu und LLamaSharp.Backend.Cuda12 (native llama.cpp-Builds) | MIT | https://github.com/SciSharp/LLamaSharp |
| llama.cpp / ggml (in den obigen Backends enthalten) | MIT | https://github.com/ggml-org/llama.cpp |
| NAudio 2.2.1 | MIT | https://github.com/naudio/NAudio |
| System.Security.Cryptography.ProtectedData 8.0.0 | MIT | https://github.com/dotnet/runtime |
| Microsoft.VisualBasic 10.3.0 | MIT | https://github.com/dotnet/runtime |
| Newsreader (Schrift für Titel und Transkripte; statische Instanzen "Newsreader Text" und "Newsreader Display", in den Apps für Windows, Android und Wear OS) | SIL Open Font License 1.1 (`Jotter.App/Fonts/OFL.txt`) | https://github.com/productiontype/Newsreader |

Nur Build- und Test-Werkzeuge (nicht ausgeliefert): xunit (Apache-2.0), Microsoft.NET.Test.Sdk (MIT), coverlet (MIT). Der Installer wird mit Inno Setup gebaut (kostenlos, freizügige Lizenz); der Setup-Code von Inno Setup ist Teil des Installers, siehe https://jrsoftware.org/files/is/license.txt.

Die MIT-lizenzierten Komponenten behalten ihre Copyright-Hinweise; ihre vollständigen Lizenztexte sind in den jeweiligen NuGet-Paketen und in den oben verlinkten Upstream-Repositories enthalten.

## NVIDIA CUDA

Die CUDA-Builds von whisper.cpp und llama.cpp (`ggml-cuda*.dll`) werden von den Upstream-Projekten gegen das NVIDIA CUDA Toolkit kompiliert. Jotter liefert **keine** separaten NVIDIA-DLLs wie `cudart64_*.dll` oder `cublas64_*.dll` aus. Für die GPU-Nutzung braucht die Nutzerin oder der Nutzer einen aktuellen NVIDIA-Treiber und das installierte NVIDIA CUDA Toolkit 12, das sie oder er von NVIDIA unter NVIDIAs eigener Lizenz bezieht (der CUDA Toolkit EULA, https://docs.nvidia.com/cuda/eula/). Die CUDA-Teile, die statisch in die Upstream-DLLs `ggml-cuda` eingebunden sind, fallen unter die Bedingungen für "Distributable Software" dieses EULA, die die Weitergabe als Teil einer Anwendung erlauben.

Falls eine künftige Jotter-Version NVIDIA-Runtime-DLLs mitliefert, dürfen nur Dateien enthalten sein, die im CUDA-EULA (Attachment A) als weitergabefähig aufgeführt sind, mit den vom EULA verlangten Hinweisen, und diese Datei muss aktualisiert werden. NVIDIAs Lizenz ist proprietär und nicht Teil der GPL; solche DLLs würden als eigenständige Programme neben Jotter liegen und NVIDIAs Lizenz behalten.

## KI-Modelle (zur Laufzeit heruntergeladen, nicht mit Jotter ausgeliefert)

Jotter lädt diese Modelle auf Wunsch der Nutzerin oder des Nutzers von Hugging Face herunter. Sie sind nicht Teil von Jotters Quellcode oder Installer, und jedes bleibt unter seiner eigenen Lizenz.

| Modell | Lizenz | Link |
| --- | --- | --- |
| OpenAI-Whisper-Modelle (ggml-Konvertierungen von whisper.cpp) | MIT | https://huggingface.co/ggerganov/whisper.cpp |
| Qwen2.5-3B-Instruct (GGUF) | Qwen Research License (nicht Apache-2.0; kommerzielle Nutzung braucht eine gesonderte Lizenz von Alibaba Cloud) | https://huggingface.co/Qwen/Qwen2.5-3B-Instruct |
