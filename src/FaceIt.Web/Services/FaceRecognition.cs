using System.Globalization;
using System.Runtime.InteropServices;
using FaceIt.Web.Data;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using OpenCvSharp;

namespace FaceIt.Web.Services;

public sealed class FaceFrameException(string message) : WebRuleException(message);

public sealed class FaceRecognition(IConfiguration config, IWebHostEnvironment environment, IDataProtectionProvider protection,
    ILogger<FaceRecognition> log) : IDisposable
{
    private const string Detector = "face_detection_yunet_2023mar.onnx";
    private const string Recognizer = "face_recognition_sface_2021dec.onnx";
    private const int PhotoLimit = 350_000;
    private static readonly Size CanvasSize = new(640, 480);
    private static readonly Point2f[] ReferencePoints =
    [new(38.2946f, 51.6963f), new(73.5318f, 51.5014f), new(56.0252f, 71.7366f), new(41.5493f, 92.3655f), new(70.7299f, 92.2041f)];
    private readonly SemaphoreSlim _gate = new(1);
    private FaceDetectorYN? _detector;
    private InferenceSession? _recognizer;

    public async Task<float[]> Capture(IFormFile? file, CancellationToken ct)
    {
        if (file is null || file.Length is < 4 or > PhotoLimit || file.ContentType != "image/jpeg")
            throw new WebRuleException("Captura una imagen JPEG desde la cámara.");
        using var stream = new MemoryStream((int)file.Length);
        await file.CopyToAsync(stream, ct);
        var data = stream.ToArray();
        if (!IsCameraJpeg(data))
            throw new WebRuleException("La imagen de cámara tiene un formato o tamaño incompatible.");

        if (!await _gate.WaitAsync(TimeSpan.FromSeconds(4), ct))
            throw new WebRuleException("El reconocimiento está ocupado. Intenta de nuevo en unos segundos.");
        try
        {
            Initialize();
            using var image = Cv2.ImDecode(data, ImreadModes.Color | ImreadModes.IgnoreOrientation);
            if (image.Empty())
                throw new WebRuleException("La cámara no devolvió una imagen válida.");
            var scale = Math.Min((double)CanvasSize.Width / image.Width, (double)CanvasSize.Height / image.Height);
            using var resized = new Mat();
            Cv2.Resize(image, resized, new Size(Math.Min(CanvasSize.Width, Math.Max(1, (int)Math.Round(image.Width * scale))),
                Math.Min(CanvasSize.Height, Math.Max(1, (int)Math.Round(image.Height * scale)))), interpolation: InterpolationFlags.Area);
            var width = CanvasSize.Width - resized.Width;
            var height = CanvasSize.Height - resized.Height;
            using var frame = new Mat();
            Cv2.CopyMakeBorder(resized, frame, height / 2, height - height / 2, width / 2, width - width / 2,
                BorderTypes.Constant, Scalar.Black);
            using var faces = new Mat();
            _detector!.Detect(frame, faces);
            if (faces.Rows == 0)
                throw new FaceFrameException("Mira de frente a la cámara con buena iluminación.");
            if (faces.Rows != 1)
                throw new FaceFrameException("Debe haber una sola persona frente a la cámara.");
            if (faces.At<float>(0, 2) < 80 || faces.At<float>(0, 3) < 80)
                throw new FaceFrameException("Acércate un poco más a la cámara.");
            using var aligned = new Mat();
            Align(frame, faces, aligned);
            var input = new DenseTensor<float>([1, 3, 112, 112]);
            var buffer = input.Buffer.Span;
            const int channel = 112 * 112;
            for (var y = 0; y < 112; y++)
                for (var x = 0; x < 112; x++)
                {
                    var pixel = aligned.At<Vec3b>(y, x);
                    var offset = y * 112 + x;
                    buffer[offset] = pixel.Item2;
                    buffer[channel + offset] = pixel.Item1;
                    buffer[2 * channel + offset] = pixel.Item0;
                }
            using var result = _recognizer!.Run([NamedOnnxValue.CreateFromTensor(_recognizer.InputNames[0], input)]);
            var vector = result.Single().AsTensor<float>().ToArray();
            if (vector.Length != 128)
                throw new WebRuleException("El modelo facial devolvió un formato incompatible.");
            var norm = Math.Sqrt(vector.Sum(value => (double)value * value));
            if (!double.IsFinite(norm) || norm <= 0)
                throw new WebRuleException("No se pudo leer el rostro. Intenta otra vez.");
            return vector.Select(value => (float)(value / norm)).ToArray();
        }
        catch (Exception error) when (error is OpenCVException or OnnxRuntimeException or DllNotFoundException or TypeInitializationException or IOException)
        {
            log.LogError(error, "Face recognition CPU initialization or inference failed");
            throw new WebRuleException("El reconocimiento facial no está disponible. Usa la contraseña.");
        }
        finally { _gate.Release(); }
    }

    public byte[] Protect(Account account, float[] face) => Protector(account).Protect(MemoryMarshal.AsBytes(face.AsSpan()).ToArray());

    public Account? Identify(IEnumerable<Account> candidates, float[] face, double threshold)
    {
        const double minimumMatchMargin = 0.08;
        var matches = candidates.Select(account => (Account: account, Score: Similarity(account, face)))
            .OrderByDescending(match => match.Score).Take(2).ToArray();
        if (matches.Length == 0 || matches[0].Score < threshold ||
            (matches.Length == 2 && matches[0].Score - matches[1].Score < minimumMatchMargin))
            return null;
        return matches[0].Account;
    }

    private double Similarity(Account account, float[] face)
    {
        if (account.ProtectedFace is null)
            return double.NegativeInfinity;
        byte[] bytes;
        try { bytes = Protector(account).Unprotect(account.ProtectedFace); }
        catch (System.Security.Cryptography.CryptographicException) { return double.NegativeInfinity; }
        try
        {
            var known = MemoryMarshal.Cast<byte, float>(bytes.AsSpan());
            if (known.Length != face.Length)
                return double.NegativeInfinity;
            double score = 0;
            for (var index = 0; index < face.Length; index++)
                score += (double)face[index] * known[index];
            return double.IsFinite(score) ? score : double.NegativeInfinity;
        }
        finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(bytes); }
    }

    private IDataProtector Protector(Account account) => protection.CreateProtector("FaceIt.Web/SFace/v1",
        account.BusinessId.ToString(CultureInfo.InvariantCulture), account.Id.ToString(CultureInfo.InvariantCulture));

    private void Initialize()
    {
        if (_recognizer is not null)
            return;
        var folder = config["Recognition:ModelsPath"] ?? Path.Combine(environment.ContentRootPath, "Models");
        var detectorPath = Path.Combine(folder, Detector);
        var recognizerPath = Path.Combine(folder, Recognizer);
        if (!File.Exists(detectorPath) || !File.Exists(recognizerPath))
            throw new FileNotFoundException("Los pesos de YuNet y SFace no están disponibles en el directorio de modelos.");
        var detector = FaceDetectorYN.Create(detectorPath, "", CanvasSize, scoreThreshold: .85f);
        try
        {
            using var options = new Microsoft.ML.OnnxRuntime.SessionOptions
            {
                IntraOpNumThreads = Math.Clamp(Environment.ProcessorCount / 2, 1, 4),
                LogSeverityLevel = OrtLoggingLevel.ORT_LOGGING_LEVEL_ERROR
            };
            _recognizer = new InferenceSession(recognizerPath, options);
        }
        catch { detector.Dispose(); throw; }
        _detector = detector;
    }

    private static void Align(Mat frame, Mat faces, Mat target)
    {
        var points = ReferencePoints.Select((_, i) => new Point2f(faces.At<float>(0, 4 + i * 2), faces.At<float>(0, 5 + i * 2))).ToArray();
        var sx = points.Average(point => (double)point.X);
        var sy = points.Average(point => (double)point.Y);
        var tx = ReferencePoints.Average(point => (double)point.X);
        var ty = ReferencePoints.Average(point => (double)point.Y);
        double energy = 0, dot = 0, cross = 0;
        for (var i = 0; i < points.Length; i++)
        {
            var x = points[i].X - sx;
            var y = points[i].Y - sy;
            var u = ReferencePoints[i].X - tx;
            var v = ReferencePoints[i].Y - ty;
            energy += x * x + y * y;
            dot += x * u + y * v;
            cross += x * v - y * u;
        }
        if (!double.IsFinite(energy) || energy < 1)
            throw new WebRuleException("No se pudo encuadrar el rostro. Intenta de nuevo.");
        var a = dot / energy;
        var b = cross / energy;
        using var transform = new Mat<double>(2, 3);
        transform.Set(0, 0, a);
        transform.Set(0, 1, -b);
        transform.Set(0, 2, tx - a * sx + b * sy);
        transform.Set(1, 0, b);
        transform.Set(1, 1, a);
        transform.Set(1, 2, ty - b * sx - a * sy);
        Cv2.WarpAffine(frame, target, transform, new Size(112, 112));
    }

    // Read the JPEG dimensions before allocating the decoder's image buffer.
    private static bool IsCameraJpeg(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 11 || bytes[0] != 0xff || bytes[1] != 0xd8)
            return false;
        var index = 2;
        while (index + 3 < bytes.Length && bytes[index++] == 0xff)
        {
            while (index < bytes.Length && bytes[index] == 0xff) index++;
            if (index + 2 >= bytes.Length) return false;
            var marker = bytes[index++];
            var length = (bytes[index] << 8) | bytes[index + 1];
            if (length < 2 || index + length > bytes.Length || marker is 0xda or 0xd9) return false;
            if (marker is 0xc0 or 0xc1 or 0xc2)
            {
                if (length < 8) return false;
                var height = (bytes[index + 3] << 8) | bytes[index + 4];
                var width = (bytes[index + 5] << 8) | bytes[index + 6];
                return width is >= 112 and <= 800 && height is >= 112 and <= 800;
            }
            index += length;
        }
        return false;
    }

    public void Dispose()
    {
        _recognizer?.Dispose();
        _detector?.Dispose();
        _gate.Dispose();
    }
}
