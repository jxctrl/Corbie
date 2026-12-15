# Komponenty zewnętrzne

Corbie (fork projektu Vision) korzysta z poniższych bibliotek i modeli. Obowiązującą wersją jest angielska: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md). Każdy z nich podlega własnej licencji; pełne treści licencji znajdują się w repozytoriach źródłowych podanych niżej.

## Dołączane do aplikacji Windows

| Komponent | Zastosowanie | Licencja | Źródło |
|---|---|---|---|
| Softcam | kamera wirtualna (filtr DirectShow) | MIT | https://github.com/tshino/softcam |
| Robust Video Matting (model `rvm_mobilenetv3_fp32.onnx`) | wycinanie osoby z tła | GPL-3.0 | https://github.com/PeterL1n/RobustVideoMatting |
| ONNX Runtime (DirectML) | uruchamianie modeli AI | MIT | https://github.com/microsoft/onnxruntime |
| OpenCvSharp | obróbka obrazu i wideo | Apache-2.0 | https://github.com/shimat/opencvsharp |
| OpenCV | obróbka obrazu i wideo (biblioteka natywna) | Apache-2.0 | https://github.com/opencv/opencv |
| CommunityToolkit.Mvvm | MVVM | MIT | https://github.com/CommunityToolkit/dotnet |
| MediaPipe Palm Detection i Hand Landmark (modele `palm_detection_mediapipe_2023feb.onnx`, `handpose_estimation_mediapipe_2023feb.onnx`, eksport ONNX z OpenCV Zoo) | rozpoznawanie dłoni dla pieczęci | Apache-2.0 | https://github.com/opencv/opencv_zoo, https://github.com/google-ai-edge/mediapipe |
| Vortice.Windows (Direct3D11, D3DCompiler) | renderowanie 3D kruków na GPU | MIT | https://github.com/amerkoleci/Vortice.Windows |

## Dołączane do aplikacji Android

| Komponent | Zastosowanie | Licencja | Źródło |
|---|---|---|---|
| .NET MAUI | interfejs aplikacji | MIT | https://github.com/dotnet/maui |
| AndroidX CameraX (powiązania .NET) | obsługa aparatu | Apache-2.0 / MIT | https://github.com/dotnet/android-libraries |
| CommunityToolkit.Mvvm | MVVM | MIT | https://github.com/CommunityToolkit/dotnet |

## Uwagi

- Softcam zawiera bibliotekę DirectShow Base Classes z Microsoft Windows Samples (licencja MIT).
- Model Robust Video Matting jest udostępniany na licencji GPL-3.0; z tego powodu cały projekt Corbie (podobnie jak oryginalny Vision) jest udostępniany na tej samej licencji.
- Modele dłoni działają lokalnie (ONNX Runtime, procesor); obraz z kamery nie jest nigdzie wysyłany.
