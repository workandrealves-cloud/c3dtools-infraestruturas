using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security;
using System.Text;

namespace C3DTools
{
    /// <summary>
    /// Escritor mínimo de documentos Word (.docx, Open XML) para as memórias descritivas: capa, índice
    /// automático, títulos numerados, parágrafos justificados, listas, equações, quadros e notas.
    /// Marcação no texto: **negrito**, ^{expoente} e _{índice}.
    /// </summary>
    public class Docx
    {
        readonly StringBuilder b = new();
        int n1, n2, n3, nQuadro;
        public string Cabecalho = "", Rodape = "";

        static string X(string s) => SecurityElement.Escape(s ?? "");

        /// Texto com marcação → runs.
        static string Runs(string s, bool negrito = false, bool italico = false, int tam = 0)
        {
            var r = new StringBuilder();
            int i = 0; bool bo = negrito, it = italico;
            var buf = new StringBuilder();
            void Run(string t, string va = null)
            {
                if (t.Length == 0) return;
                r.Append("<w:r><w:rPr>");
                if (bo) r.Append("<w:b/>");
                if (it) r.Append("<w:i/>");
                if (tam > 0) r.Append($"<w:sz w:val=\"{tam}\"/><w:szCs w:val=\"{tam}\"/>");
                if (va != null) r.Append($"<w:vertAlign w:val=\"{va}\"/>");
                r.Append($"</w:rPr><w:t xml:space=\"preserve\">{X(t)}</w:t></w:r>");
            }
            void Flush() { Run(buf.ToString()); buf.Clear(); }
            while (i < s.Length)
            {
                if (s[i] == '*' && i + 1 < s.Length && s[i + 1] == '*') { Flush(); bo = !bo; i += 2; continue; }
                if ((s[i] == '^' || s[i] == '_') && i + 1 < s.Length && s[i + 1] == '{')
                {
                    int f = s.IndexOf('}', i + 2);
                    if (f > 0) { Flush(); Run(s.Substring(i + 2, f - i - 2), s[i] == '^' ? "superscript" : "subscript"); i = f + 1; continue; }
                }
                buf.Append(s[i]); i++;
            }
            Flush();
            return r.ToString();
        }

        void P(string estilo, string runs, string ppr = "") =>
            b.Append($"<w:p><w:pPr><w:pStyle w:val=\"{estilo}\"/>{ppr}</w:pPr>{runs}</w:p>");

        public void Titulo1(string t) { n1++; n2 = 0; n3 = 0; P("Heading1", Runs($"{n1}. {t.ToUpperInvariant()}")); }
        public void Titulo2(string t) { n2++; n3 = 0; P("Heading2", Runs($"{n1}.{n2}. {t}")); }
        public void Titulo3(string t) { n3++; P("Heading3", Runs($"{n1}.{n2}.{n3}. {t}")); }
        /// Título de parte (I - MEMÓRIA DESCRITIVA...), sem numeração automática, em página nova.
        public void Parte(string t) { QuebraPagina(); P("Parte", Runs(t)); }
        public void Par(string t) => P("Corpo", Runs(t));
        public void Marcador(string t) => P("Lista", Runs("•\t" + t));
        public void Marcadores(params string[] ts) { foreach (var t in ts) Marcador(t); }
        public void Alinea(string letra, string t) => P("Lista", Runs($"{letra})\t{t}"));
        public void Nota(string t) => P("Nota", Runs(t));
        /// Equação centrada, com número opcional à direita.
        public void Equacao(string t, string num = null) =>
            P("Equacao", "<w:r><w:tab/></w:r>" + Runs(t) + (num != null ? $"<w:r><w:tab/><w:t>({X(num)})</w:t></w:r>" : ""));
        /// "em que:" seguido das variáveis.
        public void Variaveis(params (string simb, string desc)[] vs)
        {
            P("Corpo", Runs("em que:"), "<w:spacing w:after=\"40\"/>");
            foreach (var (s, d) in vs) P("Variavel", Runs($"{s}\t– {d}"));
        }
        public void QuebraPagina() => b.Append("<w:p><w:r><w:br w:type=\"page\"/></w:r></w:p>");

        public void Indice()
        {
            P("Parte", Runs("ÍNDICE"));
            b.Append("<w:p><w:pPr><w:pStyle w:val=\"Corpo\"/></w:pPr><w:r><w:fldChar w:fldCharType=\"begin\" w:dirty=\"true\"/></w:r>" +
                     "<w:r><w:instrText xml:space=\"preserve\"> TOC \\o \"1-3\" \\h \\z \\u </w:instrText></w:r><w:r><w:fldChar w:fldCharType=\"separate\"/></w:r>" +
                     "<w:r><w:t>(Índice: no Word, clicar aqui e premir F9 para atualizar.)</w:t></w:r><w:r><w:fldChar w:fldCharType=\"end\"/></w:r></w:p>");
        }

        /// Quadro numerado com legenda por cima; larguras relativas.
        public void Quadro(string legenda, string[] cab, IEnumerable<string[]> linhas, double[] larg = null, bool primeiraEsq = false)
        {
            nQuadro++;
            P("Legenda", Runs($"Quadro {nQuadro} – {legenda}"));
            int nc = cab.Length;
            larg ??= Enumerable.Repeat(1.0, nc).ToArray();
            double tot = larg.Sum(); const int W = 9300;   // largura útil em twips (A4, margens 2,5/2,0 cm)
            var g = larg.Select(l => (int)(W * l / tot)).ToArray();
            b.Append("<w:tbl><w:tblPr><w:tblStyle w:val=\"Quadro\"/><w:tblW w:w=\"" + W + "\" w:type=\"dxa\"/><w:jc w:val=\"center\"/>" +
                     "<w:tblLayout w:type=\"fixed\"/></w:tblPr><w:tblGrid>");
            foreach (var w in g) b.Append($"<w:gridCol w:w=\"{w}\"/>");
            b.Append("</w:tblGrid>");
            void Linha(string[] cs, bool cabec)
            {
                b.Append("<w:tr>" + (cabec ? "<w:trPr><w:tblHeader/><w:cantSplit/></w:trPr>" : "<w:trPr><w:cantSplit/></w:trPr>"));
                for (int k = 0; k < nc; k++)
                {
                    string sh = cabec ? "<w:shd w:val=\"clear\" w:color=\"auto\" w:fill=\"D9E2EA\"/>" : "";
                    string jc = !cabec && primeiraEsq && k == 0 ? "left" : "center";
                    b.Append($"<w:tc><w:tcPr><w:tcW w:w=\"{g[k]}\" w:type=\"dxa\"/>{sh}<w:vAlign w:val=\"center\"/></w:tcPr>" +
                             $"<w:p><w:pPr><w:pStyle w:val=\"Celula\"/><w:jc w:val=\"{jc}\"/></w:pPr>{Runs(k < cs.Length ? cs[k] : "", negrito: cabec)}</w:p></w:tc>");
                }
                b.Append("</w:tr>");
            }
            Linha(cab, true);
            foreach (var l in linhas) Linha(l, false);
            b.Append("</w:tbl>");
            P("Corpo", "", "<w:spacing w:after=\"60\"/>");
        }

        /// Quadro de duas colunas "designação ........ valor".
        public void Valores(string legenda, IEnumerable<(string d, string v)> vs) =>
            Quadro(legenda, new[] { "Parâmetro", "Valor" }, vs.Select(x => new[] { x.d, x.v }), new[] { 3.0, 1.4 }, primeiraEsq: true);

        public void Capa(string gabinete, string obra, string local, string requerente, string especialidade, string fase, string data, string versao)
        {
            P("CapaPequeno", Runs(gabinete.ToUpperInvariant()), "<w:spacing w:before=\"0\" w:after=\"2400\"/>");
            P("CapaTitulo", Runs(obra.ToUpperInvariant()));
            P("CapaSub", Runs(local));
            P("CapaSub", Runs(requerente.ToUpperInvariant()), "<w:spacing w:before=\"480\" w:after=\"1600\"/>");
            P("CapaEspecialidade", Runs("MEMÓRIA DESCRITIVA E JUSTIFICATIVA"));
            P("CapaEspecialidade", Runs(especialidade.ToUpperInvariant()));
            P("CapaSub", Runs(fase.ToUpperInvariant()), "<w:spacing w:before=\"240\" w:after=\"2400\"/>");
            P("CapaPequeno", Runs(data.ToUpperInvariant()));
            P("CapaPequeno", Runs($"Versão {versao}"));
        }

        public void Assinatura(string localData, string tecnico, string inscricao)
        {
            P("Corpo", "", "<w:spacing w:before=\"600\"/>");
            P("Assinatura", Runs(localData));
            P("Assinatura", Runs("O(A) Técnico(a) Responsável"), "<w:spacing w:before=\"240\" w:after=\"600\"/>");
            P("Assinatura", Runs("_____________________________________"));
            if (!string.IsNullOrWhiteSpace(tecnico)) P("Assinatura", Runs(tecnico));
            if (!string.IsNullOrWhiteSpace(inscricao)) P("Assinatura", Runs(inscricao));
        }

        // ------------------------------------------------------------------ gravação

        public void Gravar(string caminho)
        {
            if (File.Exists(caminho)) File.Delete(caminho);
            using var z = ZipFile.Open(caminho, ZipArchiveMode.Create);
            void E(string nome, string xml)
            {
                var e = z.CreateEntry(nome, CompressionLevel.Optimal);
                using var w = new StreamWriter(e.Open(), new UTF8Encoding(false));
                w.Write(xml);
            }
            const string NS = "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"";
            E("[Content_Types].xml", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
              "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
              "<Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/>" +
              "<Override PartName=\"/word/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.styles+xml\"/>" +
              "<Override PartName=\"/word/settings.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.settings+xml\"/>" +
              "<Override PartName=\"/word/header1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.header+xml\"/>" +
              "<Override PartName=\"/word/footer1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.footer+xml\"/>" +
              "<Override PartName=\"/docProps/core.xml\" ContentType=\"application/vnd.openxmlformats-package.core-properties+xml\"/></Types>");
            E("_rels/.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
              "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/>" +
              "<Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties\" Target=\"docProps/core.xml\"/></Relationships>");
            E("docProps/core.xml", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><cp:coreProperties xmlns:cp=\"http://schemas.openxmlformats.org/package/2006/metadata/core-properties\" " +
              "xmlns:dc=\"http://purl.org/dc/elements/1.1/\" xmlns:dcterms=\"http://purl.org/dc/terms/\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\">" +
              $"<dc:title>{X(Cabecalho)}</dc:title><dc:creator>C3DTools</dc:creator><dc:language>pt-PT</dc:language></cp:coreProperties>");
            E("word/_rels/document.xml.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
              "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/>" +
              "<Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/settings\" Target=\"settings.xml\"/>" +
              "<Relationship Id=\"rId3\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/header\" Target=\"header1.xml\"/>" +
              "<Relationship Id=\"rId4\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/footer\" Target=\"footer1.xml\"/></Relationships>");
            E("word/settings.xml", $"<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><w:settings {NS}><w:updateFields w:val=\"true\"/>" +
              "<w:defaultTabStop w:val=\"709\"/><w:characterSpacingControl w:val=\"doNotCompress\"/><w:themeFontLang w:val=\"pt-PT\"/><w:decimalSymbol w:val=\",\"/><w:listSeparator w:val=\";\"/></w:settings>");
            E("word/header1.xml", $"<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><w:hdr {NS}><w:p><w:pPr><w:pStyle w:val=\"Cabecalho\"/></w:pPr>{Runs(Cabecalho)}</w:p></w:hdr>");
            E("word/footer1.xml", $"<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><w:ftr {NS}><w:p><w:pPr><w:pStyle w:val=\"Rodape\"/></w:pPr>{Runs(Rodape)}" +
              "<w:r><w:tab/></w:r><w:r><w:fldChar w:fldCharType=\"begin\"/></w:r><w:r><w:instrText xml:space=\"preserve\"> PAGE </w:instrText></w:r><w:r><w:fldChar w:fldCharType=\"separate\"/></w:r><w:r><w:t>1</w:t></w:r><w:r><w:fldChar w:fldCharType=\"end\"/></w:r></w:p></w:ftr>");
            E("word/styles.xml", Estilos(NS));
            E("word/document.xml", $"<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><w:document {NS}><w:body>{b}" +
              "<w:sectPr><w:headerReference w:type=\"default\" r:id=\"rId3\"/><w:footerReference w:type=\"default\" r:id=\"rId4\"/>" +
              "<w:pgSz w:w=\"11906\" w:h=\"16838\"/><w:pgMar w:top=\"1418\" w:right=\"1134\" w:bottom=\"1418\" w:left=\"1418\" w:header=\"567\" w:footer=\"567\" w:gutter=\"0\"/>" +
              "<w:titlePg/></w:sectPr></w:body></w:document>");
        }

        static string Estilos(string ns)
        {
            const string F = "<w:rFonts w:ascii=\"Arial\" w:hAnsi=\"Arial\" w:cs=\"Arial\"/>";
            string Pst(string id, string nome, string ppr, string rpr, string basedOn = "Normal", bool q = true, int nivel = -1) =>
                $"<w:style w:type=\"paragraph\" w:styleId=\"{id}\"><w:name w:val=\"{nome}\"/><w:basedOn w:val=\"{basedOn}\"/>{(q ? "<w:qFormat/>" : "")}" +
                $"<w:pPr>{ppr}{(nivel >= 0 ? $"<w:outlineLvl w:val=\"{nivel}\"/>" : "")}</w:pPr><w:rPr>{rpr}</w:rPr></w:style>";
            return $"<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><w:styles {ns}>" +
                $"<w:docDefaults><w:rPrDefault><w:rPr>{F}<w:sz w:val=\"20\"/><w:szCs w:val=\"20\"/><w:lang w:val=\"pt-PT\"/></w:rPr></w:rPrDefault>" +
                "<w:pPrDefault><w:pPr><w:spacing w:after=\"120\" w:line=\"288\" w:lineRule=\"auto\"/></w:pPr></w:pPrDefault></w:docDefaults>" +
                "<w:style w:type=\"paragraph\" w:default=\"1\" w:styleId=\"Normal\"><w:name w:val=\"Normal\"/><w:qFormat/></w:style>" +
                Pst("Corpo", "Corpo de texto", "<w:jc w:val=\"both\"/>", "") +
                Pst("Heading1", "heading 1", "<w:keepNext/><w:spacing w:before=\"360\" w:after=\"160\"/>", "<w:b/><w:color w:val=\"1F3A5F\"/><w:sz w:val=\"24\"/>", nivel: 0) +
                Pst("Heading2", "heading 2", "<w:keepNext/><w:spacing w:before=\"240\" w:after=\"120\"/>", "<w:b/><w:color w:val=\"1F3A5F\"/><w:sz w:val=\"21\"/>", nivel: 1) +
                Pst("Heading3", "heading 3", "<w:keepNext/><w:spacing w:before=\"180\" w:after=\"100\"/>", "<w:b/><w:i/><w:sz w:val=\"20\"/>", nivel: 2) +
                Pst("Parte", "Parte", "<w:keepNext/><w:spacing w:before=\"240\" w:after=\"360\"/><w:pBdr><w:bottom w:val=\"single\" w:sz=\"8\" w:space=\"4\" w:color=\"1F3A5F\"/></w:pBdr>", "<w:b/><w:color w:val=\"1F3A5F\"/><w:sz w:val=\"28\"/>") +
                Pst("Lista", "Lista", "<w:jc w:val=\"both\"/><w:spacing w:after=\"60\"/><w:ind w:left=\"709\" w:hanging=\"357\"/><w:tabs><w:tab w:val=\"left\" w:pos=\"709\"/></w:tabs>", "") +
                Pst("Variavel", "Variável", "<w:spacing w:after=\"20\"/><w:ind w:left=\"1418\" w:hanging=\"709\"/><w:tabs><w:tab w:val=\"left\" w:pos=\"1418\"/></w:tabs>", "") +
                Pst("Equacao", "Equação", "<w:keepNext/><w:spacing w:before=\"120\" w:after=\"160\"/><w:tabs><w:tab w:val=\"center\" w:pos=\"4677\"/><w:tab w:val=\"right\" w:pos=\"9354\"/></w:tabs>", "<w:rFonts w:ascii=\"Cambria Math\" w:hAnsi=\"Cambria Math\"/><w:i/><w:sz w:val=\"22\"/>") +
                Pst("Nota", "Nota", "<w:jc w:val=\"both\"/><w:ind w:left=\"357\"/><w:pBdr><w:left w:val=\"single\" w:sz=\"12\" w:space=\"6\" w:color=\"9AA9B8\"/></w:pBdr>", "<w:i/><w:color w:val=\"404040\"/><w:sz w:val=\"18\"/>") +
                Pst("Legenda", "Legenda de quadro", "<w:keepNext/><w:jc w:val=\"center\"/><w:spacing w:before=\"160\" w:after=\"80\"/>", "<w:b/><w:sz w:val=\"18\"/>") +
                Pst("Celula", "Célula", "<w:spacing w:before=\"20\" w:after=\"20\" w:line=\"240\" w:lineRule=\"auto\"/>", "<w:sz w:val=\"17\"/>", q: false) +
                Pst("Cabecalho", "header", "<w:pBdr><w:bottom w:val=\"single\" w:sz=\"4\" w:space=\"4\" w:color=\"9AA9B8\"/></w:pBdr><w:spacing w:after=\"0\"/>", "<w:color w:val=\"595959\"/><w:sz w:val=\"15\"/>", q: false) +
                Pst("Rodape", "footer", "<w:pBdr><w:top w:val=\"single\" w:sz=\"4\" w:space=\"4\" w:color=\"9AA9B8\"/></w:pBdr><w:tabs><w:tab w:val=\"right\" w:pos=\"9354\"/></w:tabs><w:spacing w:after=\"0\"/>", "<w:color w:val=\"595959\"/><w:sz w:val=\"15\"/>", q: false) +
                Pst("CapaTitulo", "Capa - título", "<w:jc w:val=\"center\"/><w:spacing w:after=\"240\"/>", "<w:b/><w:color w:val=\"1F3A5F\"/><w:sz w:val=\"34\"/>") +
                Pst("CapaSub", "Capa - subtítulo", "<w:jc w:val=\"center\"/><w:spacing w:after=\"120\"/>", "<w:sz w:val=\"24\"/>") +
                Pst("CapaEspecialidade", "Capa - especialidade", "<w:jc w:val=\"center\"/><w:spacing w:after=\"120\"/>", "<w:b/><w:sz w:val=\"28\"/>") +
                Pst("CapaPequeno", "Capa - texto", "<w:jc w:val=\"center\"/><w:spacing w:after=\"60\"/>", "<w:color w:val=\"404040\"/><w:sz w:val=\"20\"/>") +
                Pst("Assinatura", "Assinatura", "<w:jc w:val=\"center\"/><w:spacing w:after=\"60\"/>", "") +
                Pst("TOC1", "toc 1", "<w:tabs><w:tab w:val=\"right\" w:leader=\"dot\" w:pos=\"9344\"/></w:tabs><w:spacing w:before=\"120\" w:after=\"40\"/>", "<w:b/>", q: false) +
                Pst("TOC2", "toc 2", "<w:tabs><w:tab w:val=\"right\" w:leader=\"dot\" w:pos=\"9344\"/></w:tabs><w:ind w:left=\"284\"/><w:spacing w:after=\"20\"/>", "", q: false) +
                Pst("TOC3", "toc 3", "<w:tabs><w:tab w:val=\"right\" w:leader=\"dot\" w:pos=\"9344\"/></w:tabs><w:ind w:left=\"567\"/><w:spacing w:after=\"20\"/>", "<w:sz w:val=\"18\"/>", q: false) +
                "<w:style w:type=\"table\" w:styleId=\"Quadro\"><w:name w:val=\"Quadro\"/><w:tblPr><w:tblBorders>" +
                "<w:top w:val=\"single\" w:sz=\"8\" w:color=\"1F3A5F\"/><w:left w:val=\"single\" w:sz=\"4\" w:color=\"9AA9B8\"/><w:bottom w:val=\"single\" w:sz=\"8\" w:color=\"1F3A5F\"/>" +
                "<w:right w:val=\"single\" w:sz=\"4\" w:color=\"9AA9B8\"/><w:insideH w:val=\"single\" w:sz=\"4\" w:color=\"BFC9D3\"/><w:insideV w:val=\"single\" w:sz=\"4\" w:color=\"BFC9D3\"/>" +
                "</w:tblBorders><w:tblCellMar><w:left w:w=\"70\" w:type=\"dxa\"/><w:right w:w=\"70\" w:type=\"dxa\"/></w:tblCellMar></w:tblPr></w:style>" +
                "</w:styles>";
        }
    }
}
