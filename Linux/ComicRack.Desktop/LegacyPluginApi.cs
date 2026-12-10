using ComicRack.Linux.Core;
using ComicRack.Linux.Desktop;

namespace cYo.Projects.ComicRack.Engine
{
    // Source compatibility only. This is not the original engine's ComicBook implementation.
    public sealed class ComicBook : ScriptComicBook
    {
        public ComicBook(ScriptBook data):base(data){}
    }
}
namespace cYo.Projects.ComicRack.Plugins
{
    using cYo.Projects.ComicRack.Engine;
    public interface IDotNetCommand {}
    public interface IBooks : IDotNetCommand { void Execute(ComicBook[] books); }
    public abstract class DotNetPlugin
    {
        public abstract string Key {get;set;}
        private string? name;
        public virtual string Name {get=>name??Key;set=>name=value;}
        public virtual string? Description {get;set;}
        public virtual string? Image {get;set;}
        public virtual bool Enabled {get;set;}=true;
        protected string ScriptPath {get;private set;}="";
        protected virtual void OnLoad(){}
        protected void Log(string message,[System.Runtime.CompilerServices.CallerMemberName]string caller="")=>Console.WriteLine($"[{Key}.{caller}] {message}");
        internal void Initialize(string folder){ScriptPath=folder;OnLoad();}
    }
}
