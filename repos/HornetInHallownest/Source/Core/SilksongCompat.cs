extern alias Silksong;
using System.Reflection;

namespace HornetInHallownest.Core;

// Silksong members whose signature differs between 1.0 and 1.1.
internal static class SilksongCompat {
    private static readonly MethodInfo bounce = typeof(Silksong::HeroController).GetMethod("Bounce")!;

    // 1.0's Bounce() is 1.1's Bounce(true).
    private static readonly object[] bounceArgs = bounce.GetParameters().Length == 0 ? [] : [true];

    private static readonly MethodInfo? setNailImbuementElement =
        typeof(Silksong::HeroNailImbuement).GetMethod("SetElement", [typeof(Silksong::NailElements)]) ??
        typeof(Silksong::HeroNailImbuement).GetMethod("SetElement", [typeof(Silksong::NailElements), typeof(bool)]);
    private static readonly int setNailImbuementElementParams = setNailImbuementElement?.GetParameters().Length ?? 0;

    internal static bool Bounce(Silksong::HeroController hero) => (bool)bounce.Invoke(hero, bounceArgs);

    // 1.0's SetElement(NailElements) is 1.1's SetElement(NailElements, bool setPrimary = true).
    internal static void SetNailImbuementElement(Silksong::HeroNailImbuement? imbuement, Silksong::NailElements element, bool setPrimary = true) {
        if (!imbuement || setNailImbuementElement == null) return;
        object[] args = setNailImbuementElementParams == 1 ? [element] : [element, setPrimary];
        setNailImbuementElement.Invoke(imbuement, args);
    }
}
