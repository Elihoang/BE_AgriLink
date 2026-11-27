using System.Text.Json;
using AgriLink_DH.Core.Configurations;
using AgriLink_DH.Share.Common;
using AgriLink_DH.Share.DTOs.Disease;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace AgriLink_DH.Api.Controllers;

/// <summary>
/// Chẩn đoán bệnh cây trồng bằng AI.
/// Hỗ trợ 2 engine:
///   - ONNX local (mặc định): model chạy offline, miễn phí, không phụ thuộc bên thứ 3.
///   - Roboflow API (legacy): gọi cloud Roboflow (cần API key, tốn phí).
/// Chỉnh engine trong appsettings.json: "DiagnoseEngine": { "UseOnnx": true/false }
/// </summary>
[ApiController]
[Route("api/diagnose")]
public class DiagnoseController : ControllerBase
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<DiagnoseController> _logger;
    private readonly RoboflowSettings _roboflowSettings;
    private readonly DiagnoseEngineSettings _engineSettings;

    // Map tên class → tiếng Việt + lời khuyên (Case-Insensitive)
    private static readonly Dictionary<string, (string Label, string Advice)> DiseaseMap =
        new(StringComparer.OrdinalIgnoreCase)
    {
        ["leaf_rust"]      = ("Gỉ sắt lá (Rust)",     "Phun thuốc gốc đồng (Bordeaux) hoặc Mancozeb. Tỉa bỏ lá bị nặng. Tránh tưới nước lên tán lá."),
        ["rust"]           = ("Gỉ sắt lá",            "Phun thuốc gốc đồng (Bordeaux) hoặc Mancozeb. Tỉa bỏ lá bị nặng. Tránh tưới nước lên tán lá."),
        ["ri_sat"]         = ("Gỉ sắt lá",            "Phun thuốc gốc đồng (Bordeaux) hoặc Mancozeb. Tỉa bỏ lá bị nặng. Tránh tưới nước lên tán lá."),
        ["brown_eye_spot"] = ("Đốm mắt nâu",          "Bổ sung dinh dưỡng (phân Kali, Boron). Phun Carbendazim hoặc Thiophanate-methyl."),
        ["dom_vong"]       = ("Đốm mắt nâu",          "Bổ sung dinh dưỡng (phân Kali, Boron). Phun Carbendazim hoặc Thiophanate-methyl."),
        ["cercospora"]     = ("Đốm lá Cercospora",    "Phun thuốc diệt nấm phổ rộng chứa Mancozeb hoặc Difenoconazole."),
        ["anthracnose"]    = ("Thán thư",             "Cắt tỉa và tiêu hủy cành/quả bị bệnh. Phun Azoxystrobin hoặc Propiconazole."),
        ["phoma"]          = ("Bệnh Phoma",           "Bệnh do nấm, phát triển mạnh khi trời lạnh mưa. Cắt cành chớm bệnh, phun Validamycin."),
        ["miner"]          = ("Sâu vẽ bùa",           "Phun thuốc trừ sâu nội hấp sớm khi mới nhú lộc non. Cắt bỏ lá bệnh."),
        ["healthy"]        = ("Khỏe mạnh (Healthy)",  "Cây đang phát triển tốt. Duy trì chế độ chăm sóc hiện tại."),
        ["khoe_manh"]      = ("Khỏe mạnh",            "Cây đang phát triển tốt. Duy trì chế độ chăm sóc hiện tại."),
        ["unhealthy"]      = ("Có dấu hiệu bệnh",     "Cây đang có dấu hiệu nhiễm bệnh. Cần đem mẫu lá đến chuyên gia nông nghiệp hoặc nhà thuốc BVTV để kiểm tra chính xác."),
    };

    public DiagnoseController(
        IHttpClientFactory httpClientFactory,
        ILogger<DiagnoseController> logger,
        IOptions<RoboflowSettings> roboflowSettings,
        IOptions<DiagnoseEngineSettings> engineSettings)
    {
        _httpClient       = httpClientFactory.CreateClient();
        _logger           = logger;
        _roboflowSettings = roboflowSettings.Value;
        _engineSettings   = engineSettings.Value;
    }

    /// <summary>
    /// Upload ảnh lá cây → AI trả về loại bệnh + lời khuyên xử lý.
    /// Engine dùng: ONNX local (mặc định) hoặc Roboflow API (legacy).
    /// </summary>
    [HttpPost]
    [Consumes("multipart/form-data")]
    public async Task<ActionResult<ApiResponse<DiagnoseResultDto>>> Diagnose(IFormFile image)
    {
        if (image == null || image.Length == 0)
            return BadRequest(ApiResponse<DiagnoseResultDto>.ErrorResponse("Vui lòng chọn ảnh."));

        if (image.Length > 10 * 1024 * 1024)
            return BadRequest(ApiResponse<DiagnoseResultDto>.ErrorResponse("Ảnh không được vượt quá 10MB."));

        _logger.LogInformation("[DIAGNOSE] Engine={Engine} File={File} Size={Size}KB",
            _engineSettings.UseOnnx ? "ONNX" : "Roboflow",
            image.FileName, image.Length / 1024);

        return _engineSettings.UseOnnx
            ? await DiagnoseWithOnnx(image)
            : await DiagnoseWithRoboflow(image);
    }

    // =========================================================
    // ENGINE 1: ONNX LOCAL (mặc định - khuyến nghị cho doanh nghiệp)
    // =========================================================

    private async Task<ActionResult<ApiResponse<DiagnoseResultDto>>> DiagnoseWithOnnx(IFormFile image)
    {
        try
        {
            var modelPath      = Path.Combine(Directory.GetCurrentDirectory(), _engineSettings.OnnxModelPath);
            var classNamesPath = Path.Combine(Directory.GetCurrentDirectory(), _engineSettings.ClassNamesPath);

            if (!System.IO.File.Exists(modelPath))
                return StatusCode(503, ApiResponse<DiagnoseResultDto>.ErrorResponse(
                    "Model ONNX chưa được cài đặt. Vui lòng liên hệ quản trị viên.", 503));

            // Load class names
            var classNames = JsonSerializer.Deserialize<List<string>>(
                await System.IO.File.ReadAllTextAsync(classNamesPath))
                ?? throw new InvalidOperationException("Không đọc được class_names.json");

            // Đọc và tiền xử lý ảnh
            using var ms = new MemoryStream();
            await image.CopyToAsync(ms);
            ms.Position = 0;
            var inputTensor = PreprocessImageToTensor(ms);

            // Chạy inference
            using var session = new InferenceSession(modelPath);
            var inputs  = new List<NamedOnnxValue> { NamedOnnxValue.CreateFromTensor("input", inputTensor) };
            using var results = session.Run(inputs);

            var outputTensor = results.First().AsTensor<float>();
            var logits       = Enumerable.Range(0, classNames.Count)
                                         .Select(i => outputTensor[0, i])
                                         .ToArray();

            // Softmax → probabilities
            var probs     = Softmax(logits);
            var topIdx    = probs.Select((p, i) => (p, i)).OrderByDescending(x => x.p).First().i;
            var topClass  = classNames[topIdx];
            var confidence = (double)probs[topIdx];

            var (label, advice) = DiseaseMap.TryGetValue(topClass, out var info)
                ? info
                : ("Không xác định", "Không nhận diện được bệnh. Vui lòng chụp lại ảnh rõ hơn.");

            var result = new DiagnoseResultDto
            {
                Disease      = topClass,
                DiseaseLabel = label,
                Confidence   = confidence,
                Advice       = advice,
            };

            _logger.LogInformation("[DIAGNOSE][ONNX] → {Label} ({Confidence:P1})", label, confidence);
            return Ok(ApiResponse<DiagnoseResultDto>.SuccessResponse(result, $"Phát hiện: {label}"));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[DIAGNOSE][ONNX] Error");
            return StatusCode(500, ApiResponse<DiagnoseResultDto>.ErrorResponse("Lỗi xử lý ảnh. Vui lòng thử lại.", 500));
        }
    }

    /// <summary>Tiền xử lý ảnh → Tensor [1, 3, 224, 224] chuẩn ImageNet</summary>
    private static DenseTensor<float> PreprocessImageToTensor(Stream imageStream)
    {
        using var image = SixLabors.ImageSharp.Image.Load<SixLabors.ImageSharp.PixelFormats.Rgb24>(imageStream);
        image.Mutate(x => x.Resize(224, 224));

        var tensor = new DenseTensor<float>([1, 3, 224, 224]);

        // ImageNet normalization
        float[] mean = [0.485f, 0.456f, 0.406f];
        float[] std  = [0.229f, 0.224f, 0.225f];

        for (int y = 0; y < 224; y++)
        {
            for (int x = 0; x < 224; x++)
            {
                var pixel = image[x, y];
                tensor[0, 0, y, x] = (pixel.R / 255f - mean[0]) / std[0]; // R
                tensor[0, 1, y, x] = (pixel.G / 255f - mean[1]) / std[1]; // G
                tensor[0, 2, y, x] = (pixel.B / 255f - mean[2]) / std[2]; // B
            }
        }

        return tensor;
    }

    /// <summary>Tính Softmax từ mảng logits</summary>
    private static float[] Softmax(float[] logits)
    {
        var max  = logits.Max();
        var exps = logits.Select(l => MathF.Exp(l - max)).ToArray();
        var sum  = exps.Sum();
        return exps.Select(e => e / sum).ToArray();
    }

    // =========================================================
    // ENGINE 2: ROBOFLOW API (legacy - giữ lại để dùng khi cần)
    // Bật lại: appsettings.json → "DiagnoseEngine": { "UseOnnx": false }
    // =========================================================

    private async Task<ActionResult<ApiResponse<DiagnoseResultDto>>> DiagnoseWithRoboflow(IFormFile image)
    {
        try
        {
            // Convert ảnh → base64
            using var ms = new MemoryStream();
            await image.CopyToAsync(ms);
            var base64Image = Convert.ToBase64String(ms.ToArray());

            // Gọi Roboflow Hosted API
            var url = $"{_roboflowSettings.BaseUrl}/{_roboflowSettings.ModelId}?api_key={_roboflowSettings.ApiKey}&name={image.FileName}";
            _logger.LogInformation("[DIAGNOSE][ROBOFLOW] Calling → Model={ModelId} File={File} Size={Size}KB",
                _roboflowSettings.ModelId, image.FileName, image.Length / 1024);

            var content  = new StringContent(base64Image);
            var response = await _httpClient.PostAsync(url, content);
            var body     = await response.Content.ReadAsStringAsync();

            _logger.LogInformation("[DIAGNOSE][ROBOFLOW] Response [{Status}]: {Body}",
                (int)response.StatusCode, body);

            if (!response.IsSuccessStatusCode)
                return StatusCode(502, ApiResponse<DiagnoseResultDto>.ErrorResponse($"Lỗi Roboflow API: {body}", 502));

            // Parse kết quả Roboflow
            // Response format: { "top": "leaf_rust", "confidence": 0.95, "predictions": [...] }
            var json       = JsonSerializer.Deserialize<JsonElement>(body);
            var topClass   = json.TryGetProperty("top",        out var t) ? t.GetString() ?? "unknown" : "unknown";
            var confidence = json.TryGetProperty("confidence", out var c) ? c.GetDouble() : 0.0;

            var (label, advice) = DiseaseMap.TryGetValue(topClass, out var info)
                ? info
                : ("Không xác định", "Không nhận diện được bệnh. Vui lòng chụp lại ảnh rõ hơn.");

            var result = new DiagnoseResultDto
            {
                Disease      = topClass,
                DiseaseLabel = label,
                Confidence   = confidence,
                Advice       = advice,
            };

            _logger.LogInformation("[DIAGNOSE][ROBOFLOW] → {Label} ({Confidence:P1})", label, confidence);
            return Ok(ApiResponse<DiagnoseResultDto>.SuccessResponse(result, $"Phát hiện: {label}"));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[DIAGNOSE][ROBOFLOW] Error");
            return StatusCode(500, ApiResponse<DiagnoseResultDto>.ErrorResponse("Lỗi xử lý. Vui lòng thử lại.", 500));
        }
    }
}
