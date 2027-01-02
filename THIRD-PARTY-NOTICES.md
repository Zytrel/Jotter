English | [Deutsch](THIRD-PARTY-NOTICES.de.md)

# Third-party notices

Jotter is licensed under the GNU General Public License, version 3 or (at your option) any later version (see `LICENSE`). It uses the components below. All of them are under licenses that are compatible with GPL-3.0-or-later. This file is informational and is not legal advice.

## Libraries shipped with Jotter

| Component | License | Link |
| --- | --- | --- |
| Whisper.net 1.9.6 | MIT | https://github.com/sandrohanea/whisper.net |
| Whisper.net.Runtime, Whisper.net.Runtime.Vulkan (1.9.0), Whisper.net.Runtime.Parakeet and Whisper.net.Runtime.Parakeet.Vulkan (native whisper.cpp / ggml builds, Windows and Linux x64, CPU and Vulkan) | MIT | https://github.com/sandrohanea/whisper.net |
| whisper.cpp / ggml (inside the runtimes above) | MIT | https://github.com/ggml-org/whisper.cpp |
| LLamaSharp 0.25.0 | MIT | https://github.com/SciSharp/LLamaSharp |
| LLamaSharp.Backend.Cpu and LLamaSharp.Backend.Vulkan (native llama.cpp builds) | MIT | https://github.com/SciSharp/LLamaSharp |
| llama.cpp / ggml (inside the backends above) | MIT | https://github.com/ggml-org/llama.cpp |
| NAudio 2.2.1 | MIT | https://github.com/naudio/NAudio |
| System.Security.Cryptography.ProtectedData 8.0.0 | MIT | https://github.com/dotnet/runtime |
| Microsoft.VisualBasic 10.3.0 | MIT | https://github.com/dotnet/runtime |
| Avalonia 12.2.2 (Linux app: Avalonia, Avalonia.Desktop, Avalonia.Themes.Simple and the packages they bring along) | MIT | https://github.com/AvaloniaUI/Avalonia |
| MicroCom.Runtime 0.11.7 (Linux app) | MIT | https://github.com/kekekeks/MicroCom |
| SkiaSharp 3.119.4 and HarfBuzzSharp 8.3.1.3, with Skia (BSD-3-Clause) and HarfBuzz (MIT) (Linux app) | MIT | https://github.com/mono/SkiaSharp |
| Tmds.DBus.Protocol 0.94.1 (Linux app) | MIT | https://github.com/tmds/Tmds.DBus |
| "Jotter UI" (typeface of the Linux app): Selawik by Microsoft, renamed and changed as its license asks, made by `Jotter.App.Linux/Fonts/make-jotter-ui.py` | SIL Open Font License 1.1 (`Jotter.App.Linux/Fonts/OFL-Selawik.txt`) | https://github.com/microsoft/Selawik |
| Newsreader (typeface for titles and transcripts; static instances "Newsreader Text" and "Newsreader Display", in the Windows, Linux, Android and Wear OS apps) | SIL Open Font License 1.1 (`Jotter.App/Fonts/OFL.txt`) | https://github.com/productiontype/Newsreader |
| Speech sample of the benchmark (Windows and Linux, `Jotter.Local/Assets/benchmark-de.wav`): three German recordings of the FLEURS dataset by Google (Conneau et al., 2022), joined and adjusted in volume | CC BY 4.0 (https://creativecommons.org/licenses/by/4.0/) | https://huggingface.co/datasets/google/fleurs |

Build and test tooling only (not shipped): xunit (Apache-2.0), Microsoft.NET.Test.Sdk (MIT), coverlet (MIT). The installer is built with Inno Setup (free, permissive license); Inno Setup's setup code is part of the installer, see https://jrsoftware.org/files/is/license.txt.

The MIT-licensed components keep their copyright notices; their full license texts are included in the respective NuGet packages and in the upstream repositories linked above.

## Libraries and model of the Android app

| Component | License | Link |
| --- | --- | --- |
| sherpa-onnx 2.0.4 (speech recognition on the phone) | Apache-2.0 | https://github.com/k2-fsa/sherpa-onnx |
| ONNX Runtime (contained in sherpa-onnx) | MIT | https://github.com/microsoft/onnxruntime |
| NVIDIA Parakeet TDT 0.6b v3 by NVIDIA, int8 ONNX conversion of the sherpa-onnx project (downloaded at runtime, not distributed with Jotter) | CC BY 4.0 | https://huggingface.co/nvidia/parakeet-tdt-0.6b-v3 |

## Vulkan

The GPU builds of whisper.cpp and llama.cpp (`ggml-vulkan*.dll`) use the Vulkan loader (`vulkan-1.dll`) that comes with the graphics driver. Jotter does not ship it. On Linux these are `libggml-vulkan*.so` and `libvulkan.so.1`.

## Used on Linux, not shipped

The Linux app starts FFmpeg (`ffmpeg`, `ffprobe`) as a separate program and loads the PulseAudio client library (`libpulse.so.0`, LGPL-2.1-or-later). Both come from the distribution.

## AI models (downloaded at runtime, not distributed with Jotter)

Jotter downloads these models on the user's request from Hugging Face. They are not part of Jotter's source or installer, and each stays under its own license.

| Model | License | Link |
| --- | --- | --- |
| OpenAI Whisper models (ggml conversions by whisper.cpp) | MIT | https://huggingface.co/ggerganov/whisper.cpp |
| NVIDIA Parakeet TDT 0.6B v3 (converted to ggml and quantized to 8 bit by ggml.ai, https://huggingface.co/ggml-org/parakeet-GGUF) | CC BY 4.0 (https://creativecommons.org/licenses/by/4.0/) | https://huggingface.co/nvidia/parakeet-tdt-0.6b-v3 |
| Qwen2.5-3B-Instruct (GGUF) | Qwen Research License (not Apache-2.0; commercial use needs a separate license from Alibaba Cloud) | https://huggingface.co/Qwen/Qwen2.5-3B-Instruct |
