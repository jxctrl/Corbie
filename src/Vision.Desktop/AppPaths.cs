using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Vision.Desktop;

public static class AppPaths
{
    private static string Assets => Path.Combine(AppContext.BaseDirectory, "Assets");

    public static string MattingModel => Path.Combine(Assets, "Models", "rvm_mobilenetv3_fp32.onnx");

    public static string PalmModel => Path.Combine(Assets, "Models", "palm_detection_mediapipe_2023feb.onnx");

    public static string HandLandmarkModel => Path.Combine(Assets, "Models", "handpose_estimation_mediapipe_2023feb.onnx");

    public static string BuiltInBackgrounds => Path.Combine(Assets, "Backgrounds");

    /// <summary>Settings and imported backgrounds. <c>CORBIE_DATA_DIR</c> redirects them (for test instances).</summary>
    public static string UserData => Environment.GetEnvironmentVariable("CORBIE_DATA_DIR") is { Length: > 0 } custom
        ? custom
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Corbie");

    public static string UserBackgrounds => Path.Combine(UserData, "Backgrounds");

    /// <summary>The clean room plates recorded by the calibration, one per camera.</summary>
    public static string RoomPlates => Path.Combine(UserData, "RoomPlates");

    public static string SettingsFile => Path.Combine(UserData, "settings.json");
}