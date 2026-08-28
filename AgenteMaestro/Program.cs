using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace AgenteMaestro
{
    internal class Program
    {
        private static readonly string ServerUrl = "ws://localhost:5000";
        private static readonly string AgentId = "PC-" + Environment.MachineName;

        static async Task Main(string[] args)
        {
            Console.Title = $"Agente Maestro - {AgentId}";
            Console.WriteLine($"[*] Iniciando Agente C# ({AgentId})...");

            while (true)
            {
                using (ClientWebSocket ws = new ClientWebSocket())
                {
                    try
                    {
                        Console.WriteLine($"[*] Conectando a {ServerUrl}...");
                        await ws.ConnectAsync(new Uri(ServerUrl), CancellationToken.None);
                        Console.WriteLine("[✓] Conectado exitosamente.");

                        // 1. Enviar registro inicial
                        var regMsg = JsonSerializer.Serialize(new { type = "register_agent", id = AgentId });
                        byte[] regBytes = Encoding.UTF8.GetBytes(regMsg);
                        await ws.SendAsync(new ArraySegment<byte>(regBytes), WebSocketMessageType.Text, true, CancellationToken.None);

                        // 2. Escuchar mensajes/chat entrantes en segundo plano
                        var cancelTokenSource = new CancellationTokenSource();
                        _ = Task.Run(() => EscucharServidor(ws, cancelTokenSource.Token));

                        // 3. Bucle de transmisión de pantalla
                        await TransmitirPantalla(ws, cancelTokenSource.Token);
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"[-] Error de conexión: {ex.Message}. Reintentando en 3 segundos...");
                        await Task.Delay(3000);
                    }
                }
            }
        }

        private static async Task TransmitirPantalla(ClientWebSocket ws, CancellationToken token)
        {
            // Escalar resolución de transmisión para máximo rendimiento (720p)
            int targetWidth = 1280;
            int targetHeight = 720;

            ImageCodecInfo jpegEncoder = GetEncoder(ImageFormat.Jpeg);
            EncoderParameters encoderParams = new EncoderParameters(1);
            encoderParams.Param[0] = new EncoderParameter(Encoder.Quality, 45L); // Calidad 45% (liviana y rápida)

            Rectangle screenBounds = Screen.PrimaryScreen.Bounds;

            using (Bitmap bmpTarget = new Bitmap(targetWidth, targetHeight))
            using (Graphics g = Graphics.FromImage(bmpTarget))
            {
                // Ajuste de interpolación de alta velocidad
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.Low;
                g.CompositingQuality = System.Drawing.Drawing2D.CompositingQuality.HighSpeed;
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.HighSpeed;

                while (ws.State == WebSocketState.Open && !token.IsCancellationRequested)
                {
                    using (MemoryStream ms = new MemoryStream())
                    {
                        // Captura rápida de pantalla completa
                        g.CopyFromScreen(screenBounds.X, screenBounds.Y, 0, 0, new Size(targetWidth, targetHeight), CopyPixelOperation.SourceCopy);

                        // Guardar fotograma comprimido directo en RAM
                        bmpTarget.Save(ms, jpegEncoder, encoderParams);
                        byte[] imageBytes = ms.ToArray();

                        // Enviar fotograma como datos binarios directos
                        await ws.SendAsync(new ArraySegment<byte>(imageBytes), WebSocketMessageType.Binary, true, CancellationToken.None);
                    }

                    // Tasa de refresco estables (~30 FPS)
                    await Task.Delay(33, token);
                }
            }
        }

        private static async Task EscucharServidor(ClientWebSocket ws, CancellationToken token)
        {
            byte[] buffer = new byte[8192];
            try
            {
                while (ws.State == WebSocketState.Open && !token.IsCancellationRequested)
                {
                    var result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), token);
                    if (result.MessageType == WebSocketMessageType.Text)
                    {
                        string json = Encoding.UTF8.GetString(buffer, 0, result.Count);
                        using (JsonDocument doc = JsonDocument.Parse(json))
                        {
                            var root = doc.RootElement;
                            if (root.TryGetProperty("type", out var type) && type.GetString() == "chat_message")
                            {
                                string texto = root.GetProperty("texto").GetString();
                                Console.ForegroundColor = ConsoleColor.Cyan;
                                Console.WriteLine($"\n[💬 MENSAJE RECIBIDO DE INTERFAZ MAESTRO]: {texto}");
                                Console.ResetColor();
                            }
                        }
                    }
                }
            }
            catch { }
        }

        private static ImageCodecInfo GetEncoder(ImageFormat format)
        {
            ImageCodecInfo[] codecs = ImageCodecInfo.GetImageEncoders();
            foreach (ImageCodecInfo codec in codecs)
            {
                if (codec.FormatID == format.Guid) return codec;
            }
            return null;
        }
    }
}