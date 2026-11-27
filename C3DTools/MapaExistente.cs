using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Anthropic;
using Anthropic.Models.Beta;
using Anthropic.Models.Beta.Messages;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using Ent = Autodesk.AutoCAD.DatabaseServices.Entity;

namespace C3DTools
{
    /// <summary>
    /// Mapa de ruído municipal existente, inserido no desenho como imagem (IMAGEATTACH) e alinhado com o levantamento
    /// (ALIGN): os níveis em cada ponto resultam da cor do pixel, classificada pela legenda do mapa.
    /// </summary>
    public class MapaImagem
    {
        public string Ficheiro; int W, H; byte[] px; int stride;
        Point3d O; Vector3d X, Y; List<ClasseCor> paleta;
        double det;

        /// Primeira imagem da layer (ou null), com os pixels carregados.
        public static MapaImagem Ler(Database db, Transaction tr, string layer, List<ClasseCor> paleta, Action<string> log)
        {
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
            foreach (ObjectId id in ms)
            {
                if (!id.ObjectClass.IsDerivedFrom(RXObject.GetClass(typeof(Ent)))) continue;
                var e = (Ent)tr.GetObject(id, OpenMode.ForRead);
                if (e is not RasterImage ri || !e.Layer.Equals(layer, StringComparison.OrdinalIgnoreCase)) continue;
                string f = null;
                try { var def = (RasterImageDef)tr.GetObject(ri.ImageDefId, OpenMode.ForRead); f = def.ActiveFileName; if (string.IsNullOrWhiteSpace(f)) f = def.SourceFileName; } catch { }
                if (f != null && !Path.IsPathRooted(f)) f = Path.Combine(Path.GetDirectoryName(db.Filename ?? "") ?? "", f);
                if (f == null || !File.Exists(f)) { log?.Invoke($"AVISO: imagem do mapa na layer {layer} nao encontrada ({f})."); continue; }
                var o = ri.Orientation;
                var m = new MapaImagem { Ficheiro = f, O = o.Origin, X = o.Xaxis, Y = o.Yaxis, paleta = paleta };
                using (var bmp = new Bitmap(f))
                {
                    m.W = bmp.Width; m.H = bmp.Height;
                    var bd = bmp.LockBits(new Rectangle(0, 0, m.W, m.H), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
                    m.stride = bd.Stride; m.px = new byte[bd.Stride * m.H];
                    Marshal.Copy(bd.Scan0, m.px, 0, m.px.Length); bmp.UnlockBits(bd);
                }
                m.det = m.X.X * m.Y.Y - m.X.Y * m.Y.X;
                log?.Invoke($"Mapa existente ({layer}): {Path.GetFileName(f)}, {m.W} x {m.H} pixels, {m.X.Length / m.W:F2} m/pixel.");
                return m;
            }
            return null;
        }

        Color Pixel(int i, int j) { int k = j * stride + i * 3; return Color.FromArgb(px[k + 2], px[k + 1], px[k]); }

        // classe de cada pixel, só nos píxeis "sólidos" (toda a vizinhança 3x3 da mesma classe): as linhas de 1-2 px
        // (ribeiras, limites, textos), mesmo de cor parecida a uma classe, e o esbatimento das arestas não contam
        double[] cls;
        double Solido(int i, int j)
        {
            if (cls == null)
            {
                var c0 = new double[W * H];
                for (int jj = 0; jj < H; jj++) for (int ii = 0; ii < W; ii++) c0[jj * W + ii] = Classifica(Pixel(ii, jj));
                var c1 = new double[W * H];
                for (int jj = 0; jj < H; jj++)
                    for (int ii = 0; ii < W; ii++)
                    {
                        double v = c0[jj * W + ii]; bool ok = !double.IsNaN(v);
                        for (int dj = -1; dj <= 1 && ok; dj++)
                            for (int di = -1; di <= 1 && ok; di++)
                            {
                                int a = Math.Clamp(ii + di, 0, W - 1), b = Math.Clamp(jj + dj, 0, H - 1);
                                if (c0[b * W + a] != v) ok = false;
                            }
                        c1[jj * W + ii] = ok ? v : double.NaN;
                    }
                cls = c1;
            }
            return cls[j * W + i];
        }

        double Classifica(Color c)
        {
            ClasseCor best = null; double dm = double.MaxValue;
            foreach (var p in paleta)
            {
                double d = Math.Pow(c.R - p.R, 2) + Math.Pow(c.G - p.G, 2) + Math.Pow(c.B - p.B, 2);
                if (d < dm) { dm = d; best = p; }
            }
            if (best == null || dm > 45 * 45) return double.NaN;          // linhas, textos, fundo
            if (best.Min <= 0) return best.Max - 2.5;
            if (best.Max >= 99) return best.Min + 2.5;
            return (best.Min + best.Max) / 2;
        }

        /// Nível (dB(A)) no ponto: classe da cor do pixel; nas linhas e textos, a classe mais frequente na vizinhança.
        public double Nivel(double x, double y)
        {
            double dx = x - O.X, dy = y - O.Y;
            double a = (dx * Y.Y - dy * Y.X) / det, b = (X.X * dy - X.Y * dx) / det;   // frações da largura e da altura
            if (a < 0 || a > 1 || b < 0 || b > 1) return double.NaN;
            int i = (int)(a * (W - 1)), j = (int)((1 - b) * (H - 1));
            // classe mais frequente numa janela 5x5 (filtro de moda): linhas finas (ribeiras, limites, textos) e píxeis
            // isolados ou esbatidos com cor parecida a uma classe não contam; nas lacunas maiores, janela crescente até 8 px
            var v = Solido(i, j);
            var cont = new Dictionary<double, int>();
            for (int r = 2; r <= 10 && cont.Count == 0; r++)
                for (int jj = Math.Max(0, j - r); jj <= Math.Min(H - 1, j + r); jj++)
                    for (int ii = Math.Max(0, i - r); ii <= Math.Min(W - 1, i + r); ii++)
                    {
                        var q = Solido(ii, jj);
                        if (!double.IsNaN(q)) cont[q] = cont.TryGetValue(q, out var n) ? n + 1 : 1;
                    }
            if (cont.Count == 0) return double.NaN;
            int max = cont.Values.Max();
            return !double.IsNaN(v) && cont.TryGetValue(v, out var nv) && nv == max ? v : cont.First(kv => kv.Value == max).Key;
        }

        // ---------------- PDF -> PNG (leitor de PDF do Windows) ----------------

        public static async Task<string> PdfParaPng(string pdf, int pagina = 1, int dpi = 300)
        {
            var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(Path.GetFullPath(pdf));
            var doc = await Windows.Data.Pdf.PdfDocument.LoadFromFileAsync(file);
            using var page = doc.GetPage((uint)Math.Max(0, Math.Min(doc.PageCount - 1, pagina - 1)));
            var png = Path.ChangeExtension(pdf, null) + (doc.PageCount > 1 ? $"_p{pagina}" : "") + ".png";
            using (var ras = new Windows.Storage.Streams.InMemoryRandomAccessStream())
            {
                await page.RenderToStreamAsync(ras, new Windows.Data.Pdf.PdfPageRenderOptions { DestinationWidth = (uint)(page.Size.Width * dpi / 72.0) });
                using var s = System.IO.WindowsRuntimeStreamExtensions.AsStreamForRead(ras.GetInputStreamAt(0));
                using var f = File.Create(png); await s.CopyToAsync(f);
            }
            return png;
        }

        // ---------------- legenda lida pelo Claude ----------------

        /// Pede ao Claude a posição de cada quadrado da legenda e o intervalo de níveis; as cores são lidas da própria imagem.
        public static async Task<(List<ClasseCor> paleta, string indicador, string fonte)> LerLegenda(string imagem, string chave)
        {
            using var bmp = new Bitmap(imagem);
            double k = Math.Min(1.0, 1800.0 / Math.Max(bmp.Width, bmp.Height));
            using var red = new Bitmap(bmp, new Size((int)(bmp.Width * k), (int)(bmp.Height * k)));
            byte[] png; using (var ms = new MemoryStream()) { red.Save(ms, ImageFormat.Png); png = ms.ToArray(); }
            JsonElement J(object o) => JsonSerializer.SerializeToElement(o);
            var esquema = new Dictionary<string, JsonElement>
            {
                ["type"] = J("object"), ["additionalProperties"] = J(false), ["required"] = J(new[] { "indicador", "fonte", "classes" }),
                ["properties"] = J(new Dictionary<string, object>
                {
                    ["indicador"] = new { type = "string", @enum = new[] { "Lden", "Ln", "Ld", "Le", "outro" } },
                    ["fonte"] = new { type = "string" },
                    ["classes"] = new Dictionary<string, object>
                    {
                        ["type"] = "array",
                        ["items"] = new Dictionary<string, object>
                        {
                            ["type"] = "object", ["additionalProperties"] = false, ["required"] = new[] { "min", "max", "x", "y" },
                            ["properties"] = new Dictionary<string, object> { ["min"] = new { type = "number" }, ["max"] = new { type = "number" }, ["x"] = new { type = "integer" }, ["y"] = new { type = "integer" } },
                        },
                    },
                }),
            };
            var client = new AnthropicClient { ApiKey = chave, Timeout = TimeSpan.FromMinutes(5) };
            var r = await client.Beta.Messages.Create(new MessageCreateParams
            {
                Model = RegulamentoIA.Modelo, MaxTokens = 8000,
                Betas = [AnthropicBeta.ServerSideFallback2026_07_01], Fallbacks = new Default(),
                OutputConfig = new BetaOutputConfig { Effort = Effort.Medium, Format = new BetaJsonOutputFormat { Schema = esquema } },
                Messages =
                [
                    new BetaUserMessageParam
                    {
                        Content = new List<BetaContentBlockParam>
                        {
                            new BetaImageBlockParam { Source = new BetaBase64ImageSource { Data = Convert.ToBase64String(png), MediaType = MediaType.ImagePng } },
                            new BetaTextBlockParam { Text = $"Esta imagem ({red.Width} x {red.Height} pixels) é um mapa de ruído. Identifica a legenda de classes de nível sonoro. Para cada classe devolve o intervalo em dB(A) (min e max; para a classe aberta inferior usa min = 0, para a superior max = 99) e as coordenadas, em pixels desta imagem (x da esquerda, y de cima), do centro do quadrado de cor da legenda, num ponto de cor uniforme. Indica o indicador do mapa (Lden, Ln...) e, em fonte, o título, a entidade e a data que constem do mapa (cadeia vazia se não constarem)." },
                        },
                    },
                ],
            });
            if (r.StopReason == "refusal") throw new InvalidOperationException("O modelo recusou o pedido.");
            var txt = string.Concat(r.Content.Select(b => b.TryPickText(out var t) ? t.Text : ""));
            using var doc = JsonDocument.Parse(txt);
            var pal = new List<ClasseCor>();
            foreach (var c in doc.RootElement.GetProperty("classes").EnumerateArray())
            {
                int x = (int)(c.GetProperty("x").GetInt32() / k), y = (int)(c.GetProperty("y").GetInt32() / k);
                var amostra = new List<Color>();
                for (int j = Math.Max(0, y - 3); j <= Math.Min(bmp.Height - 1, y + 3); j++)
                    for (int i = Math.Max(0, x - 3); i <= Math.Min(bmp.Width - 1, x + 3); i++) amostra.Add(bmp.GetPixel(i, j));
                if (amostra.Count == 0) continue;
                int Med(Func<Color, int> f) { var l = amostra.Select(f).OrderBy(v => v).ToList(); return l[l.Count / 2]; }
                pal.Add(new ClasseCor { R = Med(q => q.R), G = Med(q => q.G), B = Med(q => q.B), Min = c.GetProperty("min").GetDouble(), Max = c.GetProperty("max").GetDouble() });
            }
            return (pal.OrderBy(p => p.Min).ToList(), doc.RootElement.GetProperty("indicador").GetString(), doc.RootElement.GetProperty("fonte").GetString());
        }
    }

    /// <summary>Pesquisa na Internet (Claude com pesquisa web) de mapas, estudos de ruído e contagens de tráfego das vias.</summary>
    public static class PesquisaRuido
    {
        public class Via { public string Nome, Fonte, Observacao; public double TMDA, Pesados, Velocidade; }

        public static async Task<(List<ReferenciaRuido> refs, List<Via> vias, string resumo)> Procurar(string chave, string municipio, string freguesia, IEnumerable<string> vias)
        {
            JsonElement J(object o) => JsonSerializer.SerializeToElement(o);
            var esquema = new Dictionary<string, JsonElement>
            {
                ["type"] = J("object"), ["additionalProperties"] = J(false), ["required"] = J(new[] { "resumo", "fontes", "vias" }),
                ["properties"] = J(new Dictionary<string, object>
                {
                    ["resumo"] = new { type = "string" },
                    ["fontes"] = new Dictionary<string, object>
                    {
                        ["type"] = "array",
                        ["items"] = new Dictionary<string, object>
                        {
                            ["type"] = "object", ["additionalProperties"] = false, ["required"] = new[] { "titulo", "entidade", "ano", "url", "tipo", "nota" },
                            ["properties"] = new Dictionary<string, object>
                            {
                                ["titulo"] = new { type = "string" }, ["entidade"] = new { type = "string" }, ["ano"] = new { type = "string" }, ["url"] = new { type = "string" },
                                ["tipo"] = new { type = "string", @enum = new[] { "mapa de ruído", "estudo de ruído", "plano de redução de ruído", "contagem de tráfego", "outro" } },
                                ["nota"] = new { type = "string" },
                            },
                        },
                    },
                    ["vias"] = new Dictionary<string, object>
                    {
                        ["type"] = "array",
                        ["items"] = new Dictionary<string, object>
                        {
                            ["type"] = "object", ["additionalProperties"] = false, ["required"] = new[] { "nome", "tmda", "pesados_pct", "velocidade", "fonte", "observacao" },
                            ["properties"] = new Dictionary<string, object>
                            {
                                ["nome"] = new { type = "string" }, ["tmda"] = new { type = "number" }, ["pesados_pct"] = new { type = "number" }, ["velocidade"] = new { type = "number" },
                                ["fonte"] = new { type = "string" }, ["observacao"] = new { type = "string" },
                            },
                        },
                    },
                }),
            };
            var pedido = new StringBuilder();
            pedido.AppendLine($"Procura informação publicada sobre o ruído ambiente e o tráfego rodoviário na zona de {freguesia}, município de {municipio} (Portugal), para as vias: {string.Join("; ", vias)}.");
            pedido.AppendLine("Interessa: mapa de ruído municipal (Lden e Ln) e a sua data e entidade; estudos ou relatórios de ruído que incluam estas vias; planos municipais de redução de ruído; contagens de tráfego (TMDA, percentagem de pesados) e limites de velocidade.");
            pedido.AppendLine("Devolve só informação que encontraste nas fontes, com o endereço de cada uma. Em vias, inclui apenas as vias para as quais encontraste dados (usa 0 nos números que a fonte não indicar e explica em observacao). Em resumo, diz em poucas frases o que existe e se há um mapa de ruído municipal que possa ser descarregado e usado.");
            var client = new AnthropicClient { ApiKey = chave, Timeout = TimeSpan.FromMinutes(10) };
            var msgs = new List<BetaMessageParam> { new BetaUserMessageParam { Content = pedido.ToString() } };
            BetaMessage r = null;
            for (int volta = 0; volta < 5; volta++)
            {
                r = await client.Beta.Messages.Create(new MessageCreateParams
                {
                    Model = RegulamentoIA.Modelo, MaxTokens = 16000,
                    Betas = [AnthropicBeta.ServerSideFallback2026_07_01], Fallbacks = new Default(),
                    OutputConfig = new BetaOutputConfig { Effort = Effort.High, Format = new BetaJsonOutputFormat { Schema = esquema } },
                    Tools = [new BetaWebSearchTool20260209 { MaxUses = 8 }],
                    Messages = msgs,
                });
                if (r.StopReason != "pause_turn") break;
                // a resposta parcial (com os resultados da pesquisa) volta tal e qual como turno do assistente
                var conteudo = JsonSerializer.Deserialize<List<BetaContentBlockParam>>(JsonSerializer.Serialize(r.Content));
                msgs.Add(new BetaAssistantMessageParam { Content = conteudo });
            }
            if (r.StopReason == "refusal") throw new InvalidOperationException("O modelo recusou o pedido.");
            var txt = string.Concat(r.Content.Select(b => b.TryPickText(out var t) ? t.Text : ""));
            using var doc = JsonDocument.Parse(txt);
            var refs = doc.RootElement.GetProperty("fontes").EnumerateArray().Select(e => new ReferenciaRuido
            {
                Titulo = e.GetProperty("titulo").GetString(), Entidade = e.GetProperty("entidade").GetString(), Ano = e.GetProperty("ano").GetString(),
                Url = e.GetProperty("url").GetString(), Tipo = e.GetProperty("tipo").GetString(), Nota = e.GetProperty("nota").GetString(),
            }).ToList();
            var vs = doc.RootElement.GetProperty("vias").EnumerateArray().Select(e => new Via
            {
                Nome = e.GetProperty("nome").GetString(), TMDA = e.GetProperty("tmda").GetDouble(), Pesados = e.GetProperty("pesados_pct").GetDouble(),
                Velocidade = e.GetProperty("velocidade").GetDouble(), Fonte = e.GetProperty("fonte").GetString(), Observacao = e.GetProperty("observacao").GetString(),
            }).ToList();
            return (refs, vs, doc.RootElement.GetProperty("resumo").GetString());
        }
    }
}
