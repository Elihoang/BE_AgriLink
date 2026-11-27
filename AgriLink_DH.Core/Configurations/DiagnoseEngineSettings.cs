namespace AgriLink_DH.Core.Configurations;

/// <summary>
/// Cấu hình engine AI dùng để chẩn đoán bệnh cây.
/// Khi UseOnnx = true  → dùng model ONNX local (miễn phí, offline).
/// Khi UseOnnx = false → dùng Roboflow API (cần internet, tốn phí).
/// </summary>
public class DiagnoseEngineSettings
{
    /// <summary>
    /// true = dùng ONNX local | false = dùng Roboflow API
    /// Chỉnh trong appsettings.json: "DiagnoseEngine": { "UseOnnx": true }
    /// </summary>
    public bool UseOnnx { get; set; } = true;

    /// <summary>Đường dẫn tương đối tới file .onnx trong dự án</summary>
    public string OnnxModelPath { get; set; } = "AI/Models/coffee_disease.onnx";

    /// <summary>Đường dẫn tới file class_names.json</summary>
    public string ClassNamesPath { get; set; } = "AI/Models/class_names.json";
}
