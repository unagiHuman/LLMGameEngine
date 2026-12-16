using System.Runtime.CompilerServices;

namespace Engine.Three;

/// <summary>lil-gui style controls for a Three scene. Products keep only empty value types.</summary>
public readonly struct GUI
{
#if SHADER_DEVELOPMENT_WORKER
    private readonly string? folder;
    private GUI(string folder) => this.folder = folder;
    public GUI addFolder(string title) => new(folder + DevelopmentGui.Segment(title) + "/");

    public Controller add(object @object, string property, double? min = null, double? max = null, double? step = null,
        [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
        => Register(@object, property, min, max, step, false, file, line);

    public Controller addColor(object @object, string property, [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
        => Register(@object, property, null, null, null, true, file, line);

    private Controller Register(object target, string property, double? min, double? max, double? step, bool color, string file, int line)
        => new(THREE.SceneGui.Register(folder, target, property, min, max, step, color, $"{file}:{line}"));
#else
    public GUI addFolder(string title) => default;
    public Controller add(object @object, string property, double? min = null, double? max = null, double? step = null,
        string file = "", int line = 0) => default;
    public Controller addColor(object @object, string property, string file = "", int line = 0) => default;
#endif

    public readonly struct Controller
    {
#if SHADER_DEVELOPMENT_WORKER
        private readonly DevelopmentGui.Binding binding;
        internal Controller(DevelopmentGui.Binding binding) => this.binding = binding;
        public Controller name(string title) { binding.Title = DevelopmentGui.Segment(title); return this; }
        public Controller onChange(Action<object> callback) { binding.Changed = callback; return this; }
        public Controller onChange(Action callback) => onChange(_ => callback());
        public Controller onChange<T>(Action<T> callback)
        {
            if (!typeof(T).IsAssignableFrom(binding.Type))
                throw new ArgumentException($"THREE_GUI_CALLBACK: {binding.Name} requires {binding.Type.Name}, got {typeof(T).Name}.");
            return onChange(value => callback((T)value));
        }
#else
        public Controller name(string title) => this;
        public Controller onChange(Action<object> callback) => this;
        public Controller onChange(Action callback) => this;
        public Controller onChange<T>(Action<T> callback) => this;
#endif
        /// <summary>The CLI always reads live values, including changes made by the scene.</summary>
        public Controller listen() => this;
    }
}
