using System;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;

namespace Autodesk.AutoCAD.ApplicationServices
{
    /// Documento ativo: o desenho aberto pelo programa (C3DTools LT).
    public class Document
    {
        public string Name { get; internal set; }
        public Database Database { get; internal set; }
        public Editor Editor { get; } = new();
        public IDisposable LockDocument() => new Nada();
        class Nada : IDisposable { public void Dispose() { } }
    }

    public class DocumentCollection
    {
        public Document MdiActiveDocument { get; set; }
    }

    public static class Application
    {
        public static DocumentCollection DocumentManager { get; } = new();
        public static object GetSystemVariable(string n) => null;
        public static void SetSystemVariable(string n, object v) { }
        public static void ShowAlertDialog(string m) => DocumentManager.MdiActiveDocument?.Editor.WriteMessage("\n" + m);
    }

    public class Core { public static Application_ Application => null; }
    public class Application_ { }
}

namespace Autodesk.AutoCAD.EditorInput
{
    public enum PromptStatus { OK = 5100, Cancel = -5002, None = 5000, Error = -5001, Keyword = -5005, Other = -5003 }

    public class PromptResult { public PromptStatus Status { get; internal set; } public string StringResult { get; internal set; } }
    public class PromptPointResult : PromptResult { public Point3d Value { get; internal set; } }
    public class PromptDoubleResult : PromptResult { public double Value { get; internal set; } }
    public class PromptEntityResult : PromptResult { public ObjectId ObjectId { get; internal set; } public Point3d PickedPoint { get; internal set; } }

    public class PromptOptions { public string Message { get; set; } public PromptOptions(string m) { Message = m; } public bool AllowNone { get; set; } public void SetRejectMessage(string m) { } public void AddAllowedClass(Type t, bool b) { } }
    public class PromptStringOptions : PromptOptions { public PromptStringOptions(string m) : base(m) { } public bool AllowSpaces { get; set; } public string DefaultValue { get; set; } public bool UseDefaultValue { get; set; } }
    public class PromptDoubleOptions : PromptOptions { public PromptDoubleOptions(string m) : base(m) { } public double DefaultValue { get; set; } public bool UseDefaultValue { get; set; } public bool AllowNegative { get; set; } public bool AllowZero { get; set; } }
    public class PromptKeywordOptions : PromptOptions { public PromptKeywordOptions(string m) : base(m) { } public KeywordCollection Keywords { get; } = new(); }
    public class PromptEntityOptions : PromptOptions { public PromptEntityOptions(string m) : base(m) { } }
    public class PromptPointOptions : PromptOptions { public PromptPointOptions(string m) : base(m) { } }
    public class KeywordCollection { public string Default { get; set; } public void Add(string k) { } }

    /// Linha de comandos: as mensagens vão para o registo da janela; os pedidos de pontos usam valores fixos.
    public class Editor
    {
        public event Action<string> Mensagem;
        public void WriteMessage(string m) => Mensagem?.Invoke(m);
        public void WriteMessage(string m, params object[] a) => Mensagem?.Invoke(string.Format(m, a));
        /// Ponto devolvido aos pedidos de pontos (ex.: inserção dos perfis do C3DBASE).
        public Point3d PontoPorDefeito { get; set; }
        public PromptPointResult GetPoint(string m) => new() { Status = PromptStatus.OK, Value = PontoPorDefeito };
        public PromptPointResult GetPoint(PromptOptions o) => GetPoint(o.Message);
        public PromptResult GetString(PromptStringOptions o) => new() { Status = PromptStatus.Cancel };
        public PromptResult GetKeywords(PromptKeywordOptions o) => new() { Status = PromptStatus.Cancel };
        public PromptDoubleResult GetDouble(PromptDoubleOptions o) => new() { Status = PromptStatus.Cancel };
        public PromptEntityResult GetEntity(PromptEntityOptions o) => new() { Status = PromptStatus.Cancel };
        public Autodesk.AutoCAD.Geometry.Matrix3d CurrentUserCoordinateSystem => Autodesk.AutoCAD.Geometry.Matrix3d.Identity;
        public void Regen() { }
        public void UpdateScreen() { }
    }
}
