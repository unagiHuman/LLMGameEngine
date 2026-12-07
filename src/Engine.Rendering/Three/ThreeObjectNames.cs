namespace Engine.Three;

public static partial class THREE
{
    public partial class Object3D
    {
        public string name { get; set; } = "";

        public void traverse(Action<Object3D> callback)
        {
            ArgumentNullException.ThrowIfNull(callback);
            var pending = new Stack<Object3D>();
            pending.Push(this);
            while (pending.TryPop(out var node))
            {
                callback(node);
                for (int i = node.children.Count - 1; i >= 0; i--) pending.Push(node.children[i]);
            }
        }

        public Object3D? getObjectByName(string name)
        {
            var pending = new Stack<Object3D>();
            pending.Push(this);
            while (pending.TryPop(out var node))
            {
                if (node.name == name) return node;
                for (int i = node.children.Count - 1; i >= 0; i--) pending.Push(node.children[i]);
            }
            return null;
        }
    }
}
