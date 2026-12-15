# Third-party notices

Corbie is licensed under the GNU General Public License v3.0 (see [LICENSE](LICENSE)). It is a derivative of **Vision** by Adam Osmański (<https://github.com/adamosmanski/Vision>, GPL-3.0) and uses the components below. Each one keeps its own license; the full texts are in the source repositories linked here. A Polish version of the original notices is in [THIRD-PARTY-NOTICES.pl.md](THIRD-PARTY-NOTICES.pl.md).

## Shipped with Corbie for Windows

### Code and native libraries

| Component | Used for | License | Source |
|---|---|---|---|
| Vision (original project) | the application this project is derived from | GPL-3.0 | https://github.com/adamosmanski/Vision |
| Softcam (`softcam.dll`, DirectShow virtual camera; Copyright (c) 2020 tshino; the binary is shipped unmodified with its license text in `third_party\softcam\LICENSE`) | virtual camera output | MIT | https://github.com/tshino/softcam |
| .NET runtime and Windows Desktop runtime (self-contained, including WPF) | running the application | MIT | https://github.com/dotnet/runtime, https://github.com/dotnet/wpf |
| ONNX Runtime (`Microsoft.ML.OnnxRuntime.DirectML` 1.24.4, with `Microsoft.ML.OnnxRuntime.Managed`) | running the AI models | MIT | https://github.com/microsoft/onnxruntime |
| DirectML (`DirectML.dll`, from the `Microsoft.AI.DirectML` 1.15.4 package that ONNX Runtime DirectML depends on) | GPU acceleration for the models | Microsoft Software License Terms for DirectML (`LICENSE.txt` inside that NuGet package), which permit distributing the redistributable inside an application; its sample code is MIT. The debug layer `DirectML.Debug.dll` and all `.pdb` symbol files are not shipped in the installer | https://github.com/microsoft/DirectML |
| OpenCvSharp4 and OpenCvSharp4.runtime.win (4.14.0) | image and video processing | Apache-2.0 | https://github.com/shimat/opencvsharp |
| OpenCV (native library inside the runtime package) | image and video processing | Apache-2.0 | https://github.com/opencv/opencv |
| FFmpeg (inside `opencv_videoio_ffmpeg4140_64.dll`, as built by the OpenCV project) | decoding video files used as backgrounds | LGPL-2.1 | https://ffmpeg.org/legal.html |
| CommunityToolkit.Mvvm 8.4.2 | MVVM | MIT | https://github.com/CommunityToolkit/dotnet |
| Vortice.Direct3D11, Vortice.DXGI, Vortice.D3DCompiler, Vortice.DirectX, Vortice.Mathematics (3.9.0 / 2.1.0) | GPU rendering of the crows | MIT | https://github.com/amerkoleci/Vortice.Windows |
| SharpGen.Runtime and SharpGen.Runtime.COM (2.4.2-beta) | COM interop used by Vortice | MIT | https://github.com/SharpGenTools/SharpGenTools |
| System.Numerics.Tensors 9.0.0 | tensor helpers used by ONNX Runtime | MIT | https://github.com/dotnet/runtime |
| Microsoft Visual C++ Redistributable (x64), inside the installer | runtime for ONNX Runtime and Softcam | Microsoft Software License Terms (redistribution permitted with an application) | https://learn.microsoft.com/cpp/windows/latest-supported-vc-redist |

### AI models (files in `Assets\Models`)

| Model | Used for | License | Source |
|---|---|---|---|
| Robust Video Matting, MobileNetV3 (`rvm_mobilenetv3_fp32.onnx`) | separating the person from the background | GPL-3.0 | https://github.com/PeterL1n/RobustVideoMatting |
| MediaPipe Palm Detection (`palm_detection_mediapipe_2023feb.onnx`, ONNX export from the OpenCV Model Zoo) | finding hands for the hand seal | Apache-2.0 | https://github.com/opencv/opencv_zoo, https://github.com/google-ai-edge/mediapipe |
| MediaPipe Hand Landmark (`handpose_estimation_mediapipe_2023feb.onnx`, ONNX export from the OpenCV Model Zoo) | hand landmarks for the hand seal | Apache-2.0 | https://github.com/opencv/opencv_zoo, https://github.com/google-ai-edge/mediapipe |

The models run locally; no camera image is sent anywhere.

## Shipped with the optional Android app (from the original project)

| Component | Used for | License | Source |
|---|---|---|---|
| .NET MAUI | app interface | MIT | https://github.com/dotnet/maui |
| AndroidX CameraX (.NET bindings) | camera access | Apache-2.0 / MIT | https://github.com/dotnet/android-libraries |
| CommunityToolkit.Mvvm | MVVM | MIT | https://github.com/CommunityToolkit/dotnet |
| Open Sans Regular and Semibold (`Resources\Fonts`, from the .NET MAUI app template) | app text | Apache-2.0 for this (2011) release of the fonts | https://fonts.google.com/specimen/Open+Sans |
| Default .NET MAUI splash screen (`Resources\Splash\splash.svg`, the ".NET" lettering) | splash screen | MIT (.NET MAUI template); ".NET" is a Microsoft trademark | https://github.com/dotnet/maui |

## Used only to build, test or package (not shipped as part of the source)

| Tool | Used for | License |
|---|---|---|
| .NET SDK | building | MIT |
| xUnit | unit tests | Apache-2.0 |
| Inno Setup 6 | building the installer (its setup stub is part of the installer) | Inno Setup License (free, including for distributing installers) |

## Original assets

The Corbie application icon (`src\Vision.Desktop\Assets\appicon.ico`, `src\Vision.Mobile\Resources\AppIcon\appicon.png`, `docs\images\corbie-icon.png`) and the crow picture (`docs\images\crow-model.png`) were generated by this project's own code (`tools\Vision.EffectLab --icon` and `--gallery`) from its procedural crow model and are GPL-3.0 like the rest of the project. They contain no third-party artwork.

## Notes

- **GPL-3.0.** The Robust Video Matting model is GPL-3.0, as is the original Vision project. Corbie is therefore GPL-3.0 as a whole. Apache-2.0 and MIT components are compatible with GPL-3.0.
- **FFmpeg (LGPL).** FFmpeg is part of a separate DLL (`opencv_videoio_ffmpeg4140_64.dll`) that comes unmodified from the OpenCV runtime package and is loaded by OpenCV only when a video file is opened. The source code is available from the FFmpeg and OpenCV projects (https://ffmpeg.org/download.html, https://github.com/opencv/opencv).
- **Visual C++ runtime.** The installer includes Microsoft's unmodified `vc_redist.x64.exe`, verified against Microsoft's signature when the installer is built, and runs it only if the PC lacks a recent runtime.
- **Trademarks.** Product, company and franchise names are used only to describe compatibility or inspiration and belong to their owners. Corbie ships no official artwork, logos or music.
