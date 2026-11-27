using System;
using System.Globalization;
using System.Text.RegularExpressions;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;

namespace C3DTools
{
    /// <summary>
    /// C3DLIGACAO: define a cota de soleira de ligação à rede pública (escrita, lida de um texto do desenho
    /// ou deixada como proposta pelo cálculo), grava-a em C3DTools_esgotos.json e recalcula a rede.
    /// </summary>
    public class Ligacao
    {
        static readonly CultureInfo CI = CultureInfo.InvariantCulture;

        [CommandMethod("C3DLIGACAO")]
        public void DefinirLigacao()
        {
            var doc = Application.DocumentManager.MdiActiveDocument;
            var ed = doc.Editor;
            var pk = new PromptKeywordOptions("\nLigacao a rede publica de [Esgotos/Aguas] <Esgotos>: ") { AllowNone = true };
            pk.Keywords.Add("Esgotos"); pk.Keywords.Add("Aguas");
            pk.AppendKeywordsToMessage = false;
            var r = ed.GetKeywords(pk);
            if (r.Status == PromptStatus.OK && r.StringResult == "Aguas") LigacaoAguas(doc);
            else if (r.Status == PromptStatus.OK || r.Status == PromptStatus.None) LigacaoEsgotos(doc);
        }

        /// Água: pressão disponível, diâmetro da conduta pública e (opcional) cota, dados pela entidade gestora.
        static void LigacaoAguas(Document doc)
        {
            var ed = doc.Editor;
            try
            {
                var a = CriteriosAguas.Carregar(Esgotos.PastaDoDesenho(doc), out var caminho);
                string F(double? v, string u) => v is double x ? $"{x.ToString("0.##", CI)} {u}" : "nao definida";

                double? Pedir(string msg, double? atual, string unid, bool texto)
                {
                    var po = new PromptDoubleOptions($"\n{msg} <{F(atual, unid)}> [{(texto ? "Texto/" : "")}Nenhum]: ") { AllowNone = true };
                    if (texto) po.Keywords.Add("Texto");
                    po.Keywords.Add("Nenhum");
                    po.AppendKeywordsToMessage = false;
                    var pr = ed.GetDouble(po);
                    if (pr.Status == PromptStatus.OK) return pr.Value;
                    if (pr.Status == PromptStatus.None) return atual;
                    if (pr.Status == PromptStatus.Keyword && pr.StringResult == "Nenhum") return null;
                    if (pr.Status == PromptStatus.Keyword && pr.StringResult == "Texto") return LerDeTexto(doc) ?? atual;
                    throw new OperationCanceledException();
                }

                a.PressaoDisponivel_mca = Pedir("Pressao disponivel no ponto de ligacao (m c.a.)", a.PressaoDisponivel_mca, "m c.a.", true);
                a.DiametroCondutaPublica_mm = Pedir("Diametro da conduta publica (mm)", a.DiametroCondutaPublica_mm, "mm", false);
                a.CotaLigacao = Pedir("Cota da conduta publica no ponto de ligacao", a.CotaLigacao, "", true);
                var rs = ed.GetString(new PromptStringOptions($"\nEntidade gestora <{a.EntidadeLigacao}>: ") { AllowSpaces = true });
                if (rs.Status != PromptStatus.OK) return;
                if (!string.IsNullOrWhiteSpace(rs.StringResult)) a.EntidadeLigacao = rs.StringResult.Trim();

                a.Gravar(caminho);
                ed.WriteMessage($"\nLigacao de AGUAS ({a.EntidadeLigacao}): pressao {F(a.PressaoDisponivel_mca, "m c.a.")}, " +
                                $"conduta {F(a.DiametroCondutaPublica_mm, "mm")}, cota {F(a.CotaLigacao, "")} - gravada em {caminho}");
                ed.WriteMessage("\n(estes dados serao usados no dimensionamento da rede de aguas)");
            }
            catch (OperationCanceledException) { ed.WriteMessage("\nCancelado."); }
            catch (System.Exception ex) { ed.WriteMessage($"\nERRO C3DLIGACAO: {ex.GetType().Name}: {ex.Message}\n"); }
        }

        static void LigacaoEsgotos(Document doc)
        {
            var ed = doc.Editor;
            try
            {
                var c = CriteriosEsgotos.Carregar(Esgotos.PastaDoDesenho(doc), out var caminho, out _);
                string atual = c.CotaLigacao is double v ? v.ToString("F2", CultureInfo.InvariantCulture) : "proposta pelo calculo";
                ed.WriteMessage($"\nCota de ligacao atual: {atual} ({c.EntidadeLigacao})");

                var po = new PromptDoubleOptions("\nCota de soleira de ligacao a rede publica [Texto/Proposta]: ") { AllowNone = true };
                po.Keywords.Add("Texto"); po.Keywords.Add("Proposta");
                po.AppendKeywordsToMessage = false;
                var r = ed.GetDouble(po);
                double? nova;
                if (r.Status == PromptStatus.Keyword && r.StringResult == "Proposta") nova = null;
                else if (r.Status == PromptStatus.Keyword && r.StringResult == "Texto")
                {
                    nova = LerDeTexto(doc);
                    if (nova == null) return;
                }
                else if (r.Status == PromptStatus.OK) nova = r.Value;
                else if (r.Status == PromptStatus.None) nova = c.CotaLigacao;
                else return;

                if (nova != null)
                {
                    var ps = new PromptStringOptions($"\nEntidade gestora <{c.EntidadeLigacao}>: ") { AllowSpaces = true };
                    var rs = ed.GetString(ps);
                    if (rs.Status != PromptStatus.OK) return;
                    if (!string.IsNullOrWhiteSpace(rs.StringResult)) c.EntidadeLigacao = rs.StringResult.Trim();
                }

                c.CotaLigacao = nova;
                c.Gravar(caminho);
                ed.WriteMessage(nova is double n
                    ? $"\nCota de ligacao IMPOSTA: {n.ToString("F2", CultureInfo.InvariantCulture)} ({c.EntidadeLigacao}) - gravada em {caminho}"
                    : $"\nCota de ligacao: PROPOSTA pelo calculo - gravada em {caminho}");

                var pk = new PromptKeywordOptions("\nRecalcular a rede agora? [Sim/Nao] <Sim>: ") { AllowNone = true };
                pk.Keywords.Add("Sim"); pk.Keywords.Add("Nao");
                pk.AppendKeywordsToMessage = false;
                var rk = ed.GetKeywords(pk);
                if (rk.Status == PromptStatus.None || (rk.Status == PromptStatus.OK && rk.StringResult == "Sim"))
                    new Esgotos().CriarRede();
            }
            catch (System.Exception ex)
            {
                ed.WriteMessage($"\nERRO C3DLIGACAO: {ex.GetType().Name}: {ex.Message}\n");
            }
        }

        /// Lê a cota de um texto do desenho (ex.: "CS=120.35", "Sol. 120,35", "120.35").
        static double? LerDeTexto(Document doc)
        {
            var ed = doc.Editor;
            var pe = new PromptEntityOptions("\nSeleciona o texto com a cota de soleira: ");
            pe.SetRejectMessage("\nTem de ser um texto (TEXT/MTEXT).");
            pe.AddAllowedClass(typeof(DBText), true);
            pe.AddAllowedClass(typeof(MText), true);
            var r = ed.GetEntity(pe);
            if (r.Status != PromptStatus.OK) return null;

            string s;
            using (var tr = doc.Database.TransactionManager.StartTransaction())
            {
                var e = tr.GetObject(r.ObjectId, OpenMode.ForRead);
                s = e is DBText t ? t.TextString : ((MText)e).Text;
            }
            // número com 2 ou mais algarismos antes da vírgula/ponto (cotas altimétricas)
            var m = Regex.Match(s, @"\d{2,4}[.,]\d+|\d{2,4}");
            if (!m.Success) { ed.WriteMessage($"\nNao encontrei nenhuma cota em \"{s}\"."); return null; }
            double v = double.Parse(m.Value.Replace(',', '.'), CultureInfo.InvariantCulture);
            ed.WriteMessage($"\nTexto \"{s}\" -> cota {v.ToString("F2", CultureInfo.InvariantCulture)}");
            return v;
        }
    }
}
