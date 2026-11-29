// Ponte Kinect (Xbox 360 / Kinect v1) -> navegador
// Lê o esqueleto com o Kinect for Windows SDK 1.8 e envia por WebSocket em ws://localhost:8181/
// Também serve o boxe.html em http://localhost:8181/
// Compile com compilar_e_rodar.bat (C# 5, .NET Framework 4.5+, Windows 8 ou mais novo).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Kinect;

class KinectPonte
{
    static KinectSensor sensor;
    static Skeleton[] skels;
    static volatile string ultimo = "{\"j\":null}";
    static long seq = 0;
    static int porta = 8181;

    static readonly Dictionary<string, JointType> JUNTAS = new Dictionary<string, JointType> {
        {"head", JointType.Head},
        {"ls", JointType.ShoulderLeft}, {"rs", JointType.ShoulderRight},
        {"le", JointType.ElbowLeft},    {"re", JointType.ElbowRight},
        {"lw", JointType.WristLeft},    {"rw", JointType.WristRight},
        {"lhd", JointType.HandLeft},    {"rhd", JointType.HandRight},
        {"lh", JointType.HipLeft},      {"rh", JointType.HipRight},
        // pernas (Muay Thai): joelhos, tornozelos e pés
        {"lkn", JointType.KneeLeft},    {"rkn", JointType.KneeRight},
        {"la", JointType.AnkleLeft},    {"ra", JointType.AnkleRight},
        {"lf", JointType.FootLeft},     {"rf", JointType.FootRight}
    };

    static void Main(string[] args)
    {
        if (args.Length > 0) int.TryParse(args[0], out porta);
        Console.OutputEncoding = Encoding.UTF8;
        Console.Title = "Ponte Kinect - Boxe";
        IniciarKinect();

        var http = new HttpListener();
        http.Prefixes.Add("http://localhost:" + porta + "/");
        try { http.Start(); }
        catch (Exception e)
        {
            Console.WriteLine("Não consegui abrir a porta " + porta + ": " + e.Message);
            Console.WriteLine("Tente executar como administrador ou feche o programa que usa a porta.");
            Console.ReadKey();
            return;
        }
        Console.WriteLine("Pronto! Abra no Chrome:  http://localhost:" + porta + "/");
        Console.WriteLine("No jogo, escolha Sensor = Kinect. Feche esta janela para parar.");
        try { System.Diagnostics.Process.Start("http://localhost:" + porta + "/"); } catch { }

        while (true)
        {
            HttpListenerContext ctx;
            try { ctx = http.GetContext(); } catch { break; }
            if (ctx.Request.IsWebSocketRequest)
            {
                var c = ctx;
                Task.Run(() => AtenderWs(c));
            }
            else
            {
                ServirArquivo(ctx);
            }
        }
    }

    static void IniciarKinect()
    {
        sensor = KinectSensor.KinectSensors.FirstOrDefault(s => s.Status == KinectStatus.Connected);
        if (sensor == null)
        {
            Console.WriteLine("AVISO: nenhum Kinect encontrado. Confira o adaptador na tomada, o USB e o SDK 1.8.");
            ultimo = "{\"status\":\"sem_kinect\"}";
            KinectSensor.KinectSensors.StatusChanged += (o, e) =>
            {
                if (e.Status == KinectStatus.Connected && sensor == null) { Console.WriteLine("Kinect conectado!"); IniciarKinect(); }
            };
            return;
        }
        // Suavização baixa: golpe precisa de pouca latência
        var suave = new TransformSmoothParameters { Smoothing = 0.2f, Correction = 0.6f, Prediction = 0.3f, JitterRadius = 0.03f, MaxDeviationRadius = 0.04f };
        sensor.DepthStream.Enable(DepthImageFormat.Resolution640x480Fps30);
        sensor.SkeletonStream.Enable(suave);
        sensor.SkeletonFrameReady += QuadroEsqueleto;
        sensor.Start();
        Console.WriteLine("Kinect ligado. Fique a uns 2 metros, de frente para o sensor.");
    }

    static string N(double v) { return v.ToString("0.####", CultureInfo.InvariantCulture); }

    static void QuadroEsqueleto(object o, SkeletonFrameReadyEventArgs e)
    {
        using (var f = e.OpenSkeletonFrame())
        {
            if (f == null) return;
            if (skels == null || skels.Length != f.SkeletonArrayLength) skels = new Skeleton[f.SkeletonArrayLength];
            f.CopySkeletonDataTo(skels);
            var sk = skels.Where(s => s != null && s.TrackingState == SkeletonTrackingState.Tracked)
                          .OrderBy(s => s.Position.Z).FirstOrDefault();
            if (sk == null) { ultimo = "{\"j\":null}"; Interlocked.Increment(ref seq); return; }

            var sb = new StringBuilder("{\"j\":{");
            bool primeiro = true;
            foreach (var par in JUNTAS)
            {
                var p = sk.Joints[par.Value].Position;
                var dp = sensor.CoordinateMapper.MapSkeletonPointToDepthPoint(p, DepthImageFormat.Resolution640x480Fps30);
                if (!primeiro) sb.Append(',');
                primeiro = false;
                // [x tela 0-1, y tela 0-1, x m, y m, z m]
                sb.Append('"').Append(par.Key).Append("\":[")
                  .Append(N(dp.X / 640.0)).Append(',').Append(N(dp.Y / 480.0)).Append(',')
                  .Append(N(p.X)).Append(',').Append(N(p.Y)).Append(',').Append(N(p.Z)).Append(']');
            }
            sb.Append("}}");
            ultimo = sb.ToString();
            Interlocked.Increment(ref seq);
        }
    }

    static async Task AtenderWs(HttpListenerContext ctx)
    {
        WebSocket ws;
        try { ws = (await ctx.AcceptWebSocketAsync(null)).WebSocket; }
        catch { ctx.Response.StatusCode = 500; ctx.Response.Close(); return; }
        Console.WriteLine("Jogo conectado.");
        var buf = new byte[1024];
        var leitura = ws.ReceiveAsync(new ArraySegment<byte>(buf), CancellationToken.None);
        long enviado = -1;
        try
        {
            while (ws.State == WebSocketState.Open)
            {
                if (leitura.IsCompleted)
                {
                    if (leitura.IsFaulted || leitura.Result.MessageType == WebSocketMessageType.Close) break;
                    leitura = ws.ReceiveAsync(new ArraySegment<byte>(buf), CancellationToken.None);
                }
                long atual = Interlocked.Read(ref seq);
                if (atual != enviado || sensor == null)
                {
                    enviado = atual;
                    var bytes = Encoding.UTF8.GetBytes(ultimo);
                    await ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, CancellationToken.None);
                    if (sensor == null) await Task.Delay(1000);
                }
                else await Task.Delay(4);
            }
        }
        catch { }
        Console.WriteLine("Jogo desconectado.");
        try { ws.Abort(); } catch { }
    }

    static void ServirArquivo(HttpListenerContext ctx)
    {
        try
        {
            string nome = ctx.Request.Url.AbsolutePath.TrimStart('/');
            if (string.IsNullOrEmpty(nome)) nome = "boxe.html";
            if (nome.Contains("..") || !System.Text.RegularExpressions.Regex.IsMatch(nome, "^[A-Za-z0-9_./-]+$")) nome = "_";
            string pasta = AppDomain.CurrentDomain.BaseDirectory;
            string caminho = Path.Combine(pasta, nome.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(caminho) || !(nome.EndsWith(".html") || nome.EndsWith(".js") || nome.EndsWith(".css")))
            {
                ctx.Response.StatusCode = 404;
            }
            else
            {
                ctx.Response.ContentType = nome.EndsWith(".html") ? "text/html; charset=utf-8" : nome.EndsWith(".js") ? "text/javascript" : "text/css";
                var dados = File.ReadAllBytes(caminho);
                ctx.Response.OutputStream.Write(dados, 0, dados.Length);
            }
        }
        catch { ctx.Response.StatusCode = 500; }
        try { ctx.Response.Close(); } catch { }
    }
}
