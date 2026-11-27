using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace C3DTools
{
    /// <summary>
    /// Leitura do quadro sinótico (quadro urbanístico) da operação de loteamento, em Excel (.xlsx), sem dependências:
    /// procura as linhas "LOTE 01", "Lote 2"... e lê, pela ordem das colunas, área do lote, implantação, superfície de
    /// pavimento, logradouro, solo permeável, cota de soleira, cota de acesso, pisos acima e abaixo da soleira, altura da
    /// fachada, altura da edificação e uso (a ordem habitual dos quadros urbanísticos das câmaras municipais).
    /// </summary>
    public static class QuadroSinotico
    {
        static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

        public static List<LoteQuadro> Ler(string xlsx, Action<string> log = null)
        {
            var res = new List<LoteQuadro>();
            if (string.IsNullOrWhiteSpace(xlsx) || !File.Exists(xlsx)) return res;
            try
            {
                using var fs = new FileStream(xlsx, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var z = new ZipArchive(fs, ZipArchiveMode.Read);
                var partilhadas = new List<string>();
                var ss = z.GetEntry("xl/sharedStrings.xml");
                if (ss != null)
                    using (var s = ss.Open())
                        partilhadas = XDocument.Load(s).Root.Elements(S + "si").Select(si => string.Concat(si.Descendants(S + "t").Select(t => t.Value))).ToList();
                foreach (var folha in z.Entries.Where(e => e.FullName.StartsWith("xl/worksheets/sheet") && e.FullName.EndsWith(".xml")).OrderBy(e => e.FullName))
                {
                    XDocument doc; using (var s = folha.Open()) doc = XDocument.Load(s);
                    int colFogos = -1;          // coluna com o cabeçalho "Fogos" / "N.º de fogos"
                    foreach (var row in doc.Descendants(S + "row"))
                    {
                        var cel = row.Elements(S + "c").Select(c =>
                        {
                            string t = (string)c.Attribute("t"), v = c.Element(S + "v")?.Value ?? string.Concat(c.Descendants(S + "t").Select(x => x.Value));
                            if (t == "s" && int.TryParse(v, out var i) && i < partilhadas.Count) v = partilhadas[i];
                            return (col: Coluna((string)c.Attribute("r")), v: v?.Trim() ?? "");
                        }).Where(c => c.v != "").OrderBy(c => c.col).ToList();
                        int k = cel.FindIndex(c => Regex.IsMatch(c.v, @"^lote\s*\d+$", RegexOptions.IgnoreCase));
                        if (k < 0)
                        {
                            var cf = cel.FirstOrDefault(c => Regex.IsMatch(c.v, @"fogos", RegexOptions.IgnoreCase) && c.v.Length < 30);
                            if (cf.v != null) colFogos = cf.col;
                            continue;
                        }
                        var nome = Regex.Replace(cel[k].v, @"\s+", " ");
                        var n = Regex.Match(nome, @"\d+").Value.TrimStart('0');
                        var depois = cel.Skip(k + 1).ToList();
                        var num = depois.Select(c => double.TryParse(c.v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? (double?)d : null).ToList();
                        double D(int i) => i < num.Count && num[i].HasValue ? num[i].Value : 0;
                        var lq = new LoteQuadro
                        {
                            Lote = "Lote " + n, Area = D(0), Implantacao = D(1), SP = D(2), CotaSoleira = D(5),
                            Pisos = (int)D(7), PisosAbaixo = (int)D(8), AlturaFachada = D(9), AlturaEdificacao = D(10),
                            Uso = depois.Skip(11).FirstOrDefault(c => !double.TryParse(c.v, NumberStyles.Float, CultureInfo.InvariantCulture, out _)).v ?? "Habitação",
                        };
                        if (colFogos > 0 && cel.FirstOrDefault(c => c.col == colFogos).v is string fv
                            && double.TryParse(fv, NumberStyles.Float, CultureInfo.InvariantCulture, out var nf)) lq.Fogos = (int)Math.Round(nf);
                        if (lq.Pisos <= 0) lq.Pisos = 2;
                        if (lq.AlturaFachada <= 0) lq.AlturaFachada = 3 * lq.Pisos + 1;
                        if (lq.AlturaEdificacao <= 0) lq.AlturaEdificacao = lq.AlturaFachada + 1.5;
                        if (!res.Any(r => r.Lote == lq.Lote)) res.Add(lq);
                    }
                    if (res.Count > 0) break;
                }
                log?.Invoke($"Quadro sinotico: {res.Count} lotes lidos de {Path.GetFileName(xlsx)}.");
            }
            catch (Exception ex) { log?.Invoke($"AVISO: quadro sinotico nao lido ({ex.Message})."); }
            return res;
        }

        static int Coluna(string r)
        {
            int n = 0;
            foreach (var ch in r ?? "") { if (!char.IsLetter(ch)) break; n = n * 26 + (char.ToUpperInvariant(ch) - 'A' + 1); }
            return n;
        }

        /// Lotes do projeto: do quadro sinótico indicado nos dados da obra; se não houver, os da lista dos critérios.
        public static List<LoteQuadro> DoProjeto(string pasta, List<LoteQuadro> manuais, Action<string> log)
        {
            var m = DadosMemoria.Carregar(pasta, null, out _, out _);
            var l = Ler(m.QuadroSinotico, log);
            return l.Count > 0 ? l : manuais ?? new List<LoteQuadro>();
        }
    }

    /// <summary>
    /// N.º de fogos de cada lote e do loteamento, iguais em todas as especialidades: coluna "Fogos" do quadro
    /// sinótico (Excel) ou da lista de lotes dos dados do ruído; nos lotes sem valor, os "fogos por lote" dos dados
    /// da obra (se forem de habitação; os lotes de indústria, comércio ou equipamento sem valor não têm fogos).
    /// </summary>
    public static class FogosLotes
    {
        public static Dictionary<string, int> PorLote(string pasta, out DadosMemoria m)
        {
            m = DadosMemoria.Carregar(pasta, null, out _, out _);
            List<LoteQuadro> manuais = null;
            var fr = Path.Combine(pasta, CriteriosRuido.NomeFicheiro);
            if (File.Exists(fr)) try { manuais = Json<CriteriosRuido>.Carregar(pasta, CriteriosRuido.NomeFicheiro, out _, out _).Lotes; } catch { }
            var q = QuadroSinotico.DoProjeto(pasta, manuais, null);
            var res = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            bool Hab(LoteQuadro l) => (l.Uso ?? "").IndexOf("habita", StringComparison.OrdinalIgnoreCase) >= 0;
            if (q.Count == 0 || (!q.Any(l => l.Fogos > 0) && q.All(Hab))) return res;   // sem fogos no quadro: valores uniformes
            int porLote = Math.Max(1, m.FogosPorLote);
            foreach (var l in q)
                res[l.Lote] = l.Fogos > 0 ? l.Fogos : (l.Uso ?? "").IndexOf("habita", StringComparison.OrdinalIgnoreCase) >= 0 ? porLote : 0;
            return res;
        }

        /// Fogos de um lote (ou do ponto de entrega sem lote): o do quadro, senão os fogos por lote.
        public static int Do(Dictionary<string, int> mapa, string lote, DadosMemoria m) =>
            lote != null && mapa.TryGetValue(lote, out var f) ? f : Math.Max(1, m.FogosPorLote);

        /// Total de fogos da operação. nDesenho: n.º de lotes (ou pontos de entrega) do desenho, se não houver dados.
        public static int Total(string pasta, int nDesenho)
        {
            var mapa = PorLote(pasta, out var m);
            if (mapa.Count > 0) return mapa.Values.Sum();
            return m.NumLotes > 0 ? m.NumLotes * Math.Max(1, m.FogosPorLote) : Math.Max(nDesenho, 0);
        }
    }
}
