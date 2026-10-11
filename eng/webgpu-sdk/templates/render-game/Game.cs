using System.Globalization;
using Engine.Gameplay.Browser;

namespace BrowserRenderGameTemplate;

/// <summary>Replace this pure update with game logic; immutable Scene/Plan/assets are published separately.</summary>
public sealed class Game : IBrowserRenderGame
{
    public string InitialState => "0";
    public BrowserRenderUpdate Update(string acceptedState, BrowserRenderInput input)
    {
        int next = checked(int.Parse(acceptedState, CultureInfo.InvariantCulture) + 1);
        return new(next.ToString(CultureInfo.InvariantCulture), input.FrameUniform.ToArray(), [], []);
    }
}
