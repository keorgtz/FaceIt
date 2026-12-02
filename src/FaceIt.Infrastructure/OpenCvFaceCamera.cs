using System.Diagnostics;
using FaceIt.Application;
using FaceIt.Domain;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using OpenCvSharp;

namespace FaceIt.Infrastructure;

public sealed class OpenCvFaceCamera(string modelDirectory, ICameraCatalog cameras) : IFaceCamera
{
    private const string DetectorFile = "face_detection_yunet_2023mar.onnx";
    private const string RecognizerFile = "face_recognition_sface_2021dec.onnx";
    private static readonly Size DetectionSize = new(640, 480);
    private static readonly Point2f[] AlignmentLandmarks =
    [
        new(38.2946f, 51.6963f), new(73.5318f, 51.5014f), new(56.0252f, 71.7366f),
        new(41.5493f, 92.3655f), new(70.7299f, 92.2041f)
    ];

    public Task<FaceCapture> CaptureAsync(IStationSettings settings, IProgress<CameraFrame> preview,
        CancellationToken cancellationToken) => Task.Run(() =>
    {
        try
        {
            return Capture(settings, preview, cancellationToken);
        }
        catch (Exception error) when (error is OpenCVException or OnnxRuntimeException or IOException or
            UnauthorizedAccessException or DllNotFoundException or TypeInitializationException or EntryPointNotFoundException)
        {
            Trace.TraceError("FaceIt camera: {0}", error);
            throw new AttendanceException("No se pudo iniciar el reconocimiento. Revisa los modelos, la cámara y los permisos de Windows.");
        }
    }, cancellationToken);

    private FaceCapture Capture(IStationSettings settings, IProgress<CameraFrame> preview, CancellationToken token)
    {
        using var camera = new VideoCapture();
        OpenCamera(camera, settings);
        token.ThrowIfCancellationRequested();

        var recognitionModel = File.ReadAllBytes(Path.Combine(modelDirectory, RecognizerFile));
        using var detector = FaceDetectorYN.Create(Path.Combine(modelDirectory, DetectorFile), "",
            DetectionSize, scoreThreshold: 0.85f);
        using var inference = new FaceInference(recognitionModel, settings.Processor, settings.GpuIndex);
        using var source = new Mat();
        using var resized = new Mat();
        using var frame = new Mat();
        using var faces = new Mat();
        using var aligned = new Mat();
        var samples = new List<float[]>(3);
        var timer = Stopwatch.StartNew();
        var lastSample = TimeSpan.FromSeconds(-1);
        var receivedFrames = false;

        while (timer.Elapsed < TimeSpan.FromSeconds(15))
        {
            token.ThrowIfCancellationRequested();
            if (!camera.Read(source) || source.Empty())
            {
                token.WaitHandle.WaitOne(40);
                continue;
            }
            receivedFrames = true;
            var scale = Math.Min((double)DetectionSize.Width / source.Width, (double)DetectionSize.Height / source.Height);
            Cv2.Resize(source, resized, new Size(), scale, scale, InterpolationFlags.Area);
            var widthPadding = DetectionSize.Width - resized.Width;
            var heightPadding = DetectionSize.Height - resized.Height;
            Cv2.CopyMakeBorder(resized, frame, heightPadding / 2, heightPadding - heightPadding / 2,
                widthPadding / 2, widthPadding - widthPadding / 2, BorderTypes.Constant, Scalar.Black);
            detector.Detect(frame, faces);

            string instruction;
            if (faces.Rows != 1)
            {
                samples.Clear();
                instruction = faces.Rows == 0 ? "Mira de frente a la cámara." : "Debe haber una sola persona frente a la cámara.";
            }
            else
            {
                var bounds = FaceBounds(faces, frame);
                if (bounds.Width < 80 || bounds.Height < 80)
                {
                    samples.Clear();
                    instruction = "Acércate a la cámara y mantén el rostro completo en el cuadro.";
                }
                else
                {
                    if (timer.Elapsed - lastSample >= TimeSpan.FromMilliseconds(450))
                    {
                        AlignFace(frame, faces, aligned);
                        var sample = inference.Embed(aligned);
                        if (samples.Count > 0 && Similarity(samples[0], sample) < 0.55)
                            samples.Clear();
                        samples.Add(sample);
                        lastSample = timer.Elapsed;
                    }
                    instruction = $"Mantén la mirada al frente · {samples.Count} de 3";
                    Cv2.Rectangle(frame, bounds, new Scalar(255, 144, 30), 2);
                }
            }

            Cv2.Flip(frame, frame, FlipMode.Y);
            Cv2.ImEncode(".jpg", frame, out var previewBytes);
            preview.Report(new CameraFrame(previewBytes, $"{instruction}   |   {inference.ProcessorLabel}"));
            if (samples.Count == 3)
            {
                token.ThrowIfCancellationRequested();
                var average = new float[samples[0].Length];
                foreach (var sample in samples)
                    for (var index = 0; index < sample.Length; index++)
                        average[index] += sample[index];
                return new FaceCapture(FaceInference.Normalize(average), inference.ProcessorLabel);
            }
            token.WaitHandle.WaitOne(75);
        }

        throw new AttendanceException(receivedFrames
            ? "No se pudo capturar un rostro estable. Prueba de nuevo con luz frontal o usa la contraseña."
            : "La webcam se abrió, pero no entregó imágenes. Revisa si está ocupada o si Windows bloqueó el acceso.");
    }

    private void OpenCamera(VideoCapture camera, IStationSettings settings)
    {
        if (settings.CameraDeviceId is not { } deviceId)
        {
            if (!camera.Open(settings.CameraIndex, VideoCaptureAPIs.DSHOW) &&
                !camera.Open(settings.CameraIndex, VideoCaptureAPIs.MSMF))
                throw new AttendanceException("No se pudo abrir la webcam. Revisa la conexión, los permisos y si otra aplicación la está usando.");
            camera.Set(VideoCaptureProperties.FrameWidth, 640);
            camera.Set(VideoCaptureProperties.FrameHeight, 480);
            return;
        }

        var selected = FindSelected();
        if (!camera.Open(selected.CaptureIndex, VideoCaptureAPIs.DSHOW))
            throw new AttendanceException($"No se pudo abrir «{selected.Name}». Revisa los permisos y si otra aplicación la está usando.");
        if (FindSelected().CaptureIndex != selected.CaptureIndex)
            throw new AttendanceException("La lista de webcams cambió al abrir la cámara. Vuelve a intentarlo.");

        CameraDevice FindSelected() => cameras.ListDevices().FirstOrDefault(device =>
            StringComparer.OrdinalIgnoreCase.Equals(device.Id, deviceId))
            ?? throw new AttendanceException("La webcam seleccionada no está disponible. Conéctala o selecciona otra en Configuración.");
    }

    private static Rect FaceBounds(Mat faces, Mat frame)
    {
        var left = (int)faces.At<float>(0, 0);
        var top = (int)faces.At<float>(0, 1);
        var width = (int)faces.At<float>(0, 2);
        var height = (int)faces.At<float>(0, 3);
        return new Rect(left, top, width, height).Intersect(new Rect(0, 0, frame.Width, frame.Height));
    }

    internal static void AlignFace(Mat frame, Mat face, Mat aligned)
    {
        var landmarks = AlignmentLandmarks.Select((_, index) =>
            new Point2f(face.At<float>(0, 4 + 2 * index), face.At<float>(0, 5 + 2 * index))).ToArray();
        var sourceX = landmarks.Average(point => (double)point.X);
        var sourceY = landmarks.Average(point => (double)point.Y);
        var targetX = AlignmentLandmarks.Average(point => (double)point.X);
        var targetY = AlignmentLandmarks.Average(point => (double)point.Y);
        double energy = 0, dot = 0, cross = 0;

        // Fit one uniform scale and rotation to all five landmarks.
        for (var index = 0; index < landmarks.Length; index++)
        {
            var x = landmarks[index].X - sourceX;
            var y = landmarks[index].Y - sourceY;
            var u = AlignmentLandmarks[index].X - targetX;
            var v = AlignmentLandmarks[index].Y - targetY;
            energy += x * x + y * y;
            dot += x * u + y * v;
            cross += x * v - y * u;
        }
        if (!double.IsFinite(energy) || energy < 1)
            throw new AttendanceException("No se pudo encuadrar el rostro. Vuelve a intentarlo.");

        var a = dot / energy;
        var b = cross / energy;
        using var transform = new Mat<double>(2, 3);
        transform.Set(0, 0, a);
        transform.Set(0, 1, -b);
        transform.Set(0, 2, targetX - a * sourceX + b * sourceY);
        transform.Set(1, 0, b);
        transform.Set(1, 1, a);
        transform.Set(1, 2, targetY - b * sourceX - a * sourceY);
        Cv2.WarpAffine(frame, aligned, transform, new Size(112, 112));
    }

    private static double Similarity(float[] first, float[] second)
    {
        double dotProduct = 0;
        for (var index = 0; index < first.Length; index++)
            dotProduct += first[index] * second[index];
        return dotProduct;
    }
}

internal sealed class FaceInference : IDisposable
{
    private const int Size = 112;
    private readonly byte[] _model;
    private InferenceSession _session;
    private bool _usingGpu;

    public FaceInference(byte[] model, FaceProcessor processor, int gpuIndex)
    {
        _model = model;
        ProcessorLabel = "CPU";
        if (processor == FaceProcessor.Gpu)
        {
            try
            {
                _session = CreateSession(gpuIndex);
                _usingGpu = true;
                ProcessorLabel = "GPU (DirectML)";
                return;
            }
            catch (OnnxRuntimeException error)
            {
                Trace.TraceWarning("FaceIt DirectML: {0}", error.Message);
                ProcessorLabel = "CPU (GPU no disponible)";
            }
        }
        _session = CreateSession(null);
    }

    public string ProcessorLabel { get; private set; }

    public float[] Embed(Mat aligned)
    {
        var input = new DenseTensor<float>(new[] { 1, 3, Size, Size });
        var pixels = input.Buffer.Span;
        var channelLength = Size * Size;
        for (var y = 0; y < Size; y++)
        {
            for (var x = 0; x < Size; x++)
            {
                var color = aligned.At<Vec3b>(y, x);
                var index = y * Size + x;
                pixels[index] = color.Item2;
                pixels[channelLength + index] = color.Item1;
                pixels[2 * channelLength + index] = color.Item0;
            }
        }

        try
        {
            return Run(input);
        }
        catch (OnnxRuntimeException error) when (_usingGpu)
        {
            Trace.TraceWarning("FaceIt DirectML: {0}", error.Message);
            var cpu = CreateSession(null);
            _session.Dispose();
            _session = cpu;
            _usingGpu = false;
            ProcessorLabel = "CPU (GPU no disponible)";
            return Run(input);
        }
    }

    private float[] Run(DenseTensor<float> input)
    {
        using var output = _session.Run([NamedOnnxValue.CreateFromTensor(_session.InputNames[0], input)]);
        var embedding = output.Single().AsTensor<float>().ToArray();
        if (embedding.Length != 128)
            throw new AttendanceException("El modelo facial devolvió un formato incompatible.");
        return Normalize(embedding);
    }

    private InferenceSession CreateSession(int? gpuIndex)
    {
        using var options = new SessionOptions
        {
            IntraOpNumThreads = Math.Clamp(Environment.ProcessorCount / 2, 1, 4),
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
            LogSeverityLevel = OrtLoggingLevel.ORT_LOGGING_LEVEL_ERROR
        };
        if (gpuIndex is int index)
        {
            options.EnableMemoryPattern = false;
            options.ExecutionMode = ExecutionMode.ORT_SEQUENTIAL;
            options.AppendExecutionProvider_DML(index);
        }
        return new InferenceSession(_model, options);
    }

    internal static float[] Normalize(float[] embedding)
    {
        var norm = Math.Sqrt(embedding.Sum(value => (double)value * value));
        if (!double.IsFinite(norm) || norm <= 0)
            throw new AttendanceException("No se pudo calcular una plantilla facial válida.");

        for (var index = 0; index < embedding.Length; index++)
            embedding[index] = (float)(embedding[index] / norm);
        return embedding;
    }

    public void Dispose() => _session.Dispose();
}
