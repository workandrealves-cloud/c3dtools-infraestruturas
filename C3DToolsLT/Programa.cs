using System;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace C3DTools
{
    static class Programa
    {
        /// Sem argumentos: janela. Com argumentos: "C3DToolsLT entrada.dwg [saida.dwg] [COMANDO ...]" (registo na consola).
        [STAThread]
        static int Main(string[] args)
        {
            if (args.Length == 4 && args[0] == "--captura-dados")
            {
                Application.EnableVisualStyles();
                using var f = new DadosProjeto(args[1]) { StartPosition = FormStartPosition.Manual, Location = new System.Drawing.Point(-3000, -3000), ShowInTaskbar = false };
                f.Show(); ((TabControl)f.Controls[0]).SelectedIndex = int.Parse(args[3]); Application.DoEvents();
                using var b = new System.Drawing.Bitmap(f.Width, f.Height); f.DrawToBitmap(b, new System.Drawing.Rectangle(0, 0, f.Width, f.Height)); b.Save(args[2]);
                return 0;
            }
            if (args.Length == 3 && args[0] == "--polilinhas")
            {
                var cad = ACadSharp.IO.DwgReader.Read(args[1]);
                foreach (var e in cad.Entities.OfType<ACadSharp.Entities.LwPolyline>().Where(e => e.Layer?.Name.StartsWith(args[2], StringComparison.OrdinalIgnoreCase) == true))
                    Console.WriteLine($"{e.Layer.Name} fechada={e.IsClosed} n={e.Vertices.Count}: " + string.Join(" ", e.Vertices.Select(v => $"{v.Location.X:F2},{v.Location.Y:F2}")));
                foreach (var e in cad.Entities.OfType<ACadSharp.Entities.MText>().Where(e => e.Layer?.Name.StartsWith(args[2], StringComparison.OrdinalIgnoreCase) == true))
                    Console.WriteLine($"TXT {e.InsertPoint.X:F1},{e.InsertPoint.Y:F1}: {e.Value}");
                foreach (var e in cad.Entities.OfType<ACadSharp.Entities.TextEntity>().Where(e => e.Layer?.Name.StartsWith(args[2], StringComparison.OrdinalIgnoreCase) == true))
                    Console.WriteLine($"TXT {e.InsertPoint.X:F1},{e.InsertPoint.Y:F1} rot={e.Rotation:F3} h={(int)e.HorizontalAlignment} al={e.AlignmentPoint.X:F1},{e.AlignmentPoint.Y:F1}: {e.Value}");
                return 0;
            }
            if (args.Length == 2 && args[0] == "--camadas")
            {
                var cad = ACadSharp.IO.DwgReader.Read(args[1]);
                foreach (var g in cad.Entities.GroupBy(e => e.Layer?.Name + " | " + e.GetType().Name).OrderBy(g => g.Key)) Console.WriteLine($"{g.Count(),6}  {g.Key}");
                return 0;
            }
            if (args.Length == 2 && args[0] == "--inserts")
            {
                var cad = Autodesk.AutoCAD.DatabaseServices.LeituraDxf.Ler(args[1]);
                foreach (var i in cad.Entities.OfType<ACadSharp.Entities.Insert>())
                    Console.WriteLine($"INSERT {i.Block?.Name} layer={i.Layer?.Name} p={i.InsertPoint.X:F3},{i.InsertPoint.Y:F3} esc={i.XScale:F4} rot={i.Rotation:F4} xref={i.Block?.BlockEntity?.XRefPath}");
                double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
                foreach (var e in cad.Entities.Where(e => e is not ACadSharp.Entities.Insert))
                    try { var b = e.GetBoundingBox(); if (double.IsFinite(b.Min.X) && Math.Abs(b.Min.X) < 1e7) { x0 = Math.Min(x0, b.Min.X); y0 = Math.Min(y0, b.Min.Y); x1 = Math.Max(x1, b.Max.X); y1 = Math.Max(y1, b.Max.Y); } } catch { }
                Console.WriteLine($"EXTENSAO {x0:F1},{y0:F1} .. {x1:F1},{y1:F1}  ({cad.Entities.Count()} entidades)");
                foreach (var g in cad.Entities.GroupBy(e => e.Layer?.Name).OrderByDescending(g => g.Count()).Take(25)) Console.WriteLine($"{g.Count(),6}  {g.Key}");
                return 0;
            }
            if (args.Length == 2 && args[0] == "--captura") { Application.EnableVisualStyles(); Janela.Capturar(args[1]); return 0; }
            if (args.Length > 0)
            {
                string entrada = Path.GetFullPath(args[0]);
                string saida = args.Length > 1 && !args[1].StartsWith("C3D", StringComparison.OrdinalIgnoreCase) ? Path.GetFullPath(args[1]) : Janela.SaidaPorDefeito(entrada);
                var cmds = args.Skip(1).Where(a => a.StartsWith("C3D", StringComparison.OrdinalIgnoreCase)).Select(a => a.ToUpperInvariant()).ToList();
                if (cmds.Count == 0) cmds = Motor.Comandos.Select(c => c.cmd).ToList();
                var log = new StreamWriter(Path.ChangeExtension(saida, ".log"), false, new System.Text.UTF8Encoding(true)) { AutoFlush = true };
                bool ok = Motor.Correr(entrada, saida, cmds, m => { log.WriteLine(m); Console.WriteLine(m); });
                return ok ? 0 : 1;
            }
            Application.EnableVisualStyles();
            Application.SetHighDpiMode(HighDpiMode.SystemAware);
            Application.Run(new Janela());
            return 0;
        }
    }
}
