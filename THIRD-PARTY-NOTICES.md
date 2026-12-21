English | [Deutsch](THIRD-PARTY-NOTICES.de.md)

# Third-party notices

Jotter is licensed under the GNU General Public License, version 3 or (at your option) any later version (see `LICENSE`). It uses the components below. All of them are under licenses that are compatible with GPL-3.0-or-later. This file is informational and is not legal advice.

## Libraries shipped with Jotter

| Component | License | Link |
| --- | --- | --- |
| Whisper.net 1.8.1 | MIT | https://github.com/sandrohanea/whisper.net |
| Whisper.net.Runtime and Whisper.net.Runtime.Cuda (native whisper.cpp / ggml builds, Windows x64 CPU and CUDA) | MIT | https://github.com/sandrohanea/whisper.net |
| whisper.cpp / ggml (inside the runtimes above) | MIT | https://github.com/ggml-org/whisper.cpp |
| LLamaSharp 0.25.0 | MIT | https://github.com/SciSharp/LLamaSharp |
| LLamaSharp.Backend.Cpu and LLamaSharp.Backend.Cuda12 (native llama.cpp builds) | MIT | https://github.com/SciSharp/LLamaSharp |
| llama.cpp / ggml (inside the backends above) | MIT | https://github.com/ggml-org/llama.cpp |
| NAudio 2.2.1 | MIT | https://github.com/naudio/NAudio |
| System.Security.Cryptography.ProtectedData 8.0.0 | MIT | https://github.com/dotnet/runtime |
| Microsoft.VisualBasic 10.3.0 | MIT | https://github.com/dotnet/runtime |
| Newsreader (typeface for titles and transcripts; static instances "Newsreader Text" and "Newsreader Display", in the Windows, Android and Wear OS apps) | SIL Open Font License 1.1 (`Jotter.App/Fonts/OFL.txt`) | https://github.com/productiontype/Newsreader |

Build and test tooling only (not shipped): xunit (Apache-2.0), Microsoft.NET.Test.Sdk (MIT), coverlet (MIT). The installer is built with Inno Setup (free, permissive license); Inno Setup's setup code is part of the installer, see https://jrsoftware.org/files/is/license.txt.

The MIT-licensed components keep their copyright notices; their full license texts are included in the respective NuGet packages and in the upstream repositories linked above.

## NVIDIA CUDA

The CUDA builds of whisper.cpp and llama.cpp (`ggml-cuda*.dll`) are compiled by the upstream projects against the NVIDIA CUDA Toolkit. Jotter does **not** ship separate NVIDIA DLLs such as `cudart64_*.dll` or `cublas64_*.dll`. For GPU use, the user needs a recent NVIDIA driver and the NVIDIA CUDA Toolkit 12 installed, which the user obtains from NVIDIA under NVIDIA's own license (the CUDA Toolkit EULA, https://docs.nvidia.com/cuda/eula/). The CUDA parts that are linked statically into the upstream `ggml-cuda` DLLs fall under the "Distributable Software" terms of that EULA, which allow redistribution as part of an application.

If a future Jotter version bundles NVIDIA runtime DLLs, only files listed as distributable in the CUDA EULA (Attachment A) may be included, with the notices that the EULA requires, and this file must be updated. NVIDIA's license is proprietary and is not under the GPL; such DLLs would sit next to Jotter as separate programs and would keep NVIDIA's license.

## AI models (downloaded at runtime, not distributed with Jotter)

Jotter downloads these models on the user's request from Hugging Face. They are not part of Jotter's source or installer, and each stays under its own license.

| Model | License | Link |
| --- | --- | --- |
| OpenAI Whisper models (ggml conversions by whisper.cpp) | MIT | https://huggingface.co/ggerganov/whisper.cpp |
| Qwen2.5-3B-Instruct (GGUF) | Qwen Research License (not Apache-2.0; commercial use needs a separate license from Alibaba Cloud) | https://huggingface.co/Qwen/Qwen2.5-3B-Instruct |
