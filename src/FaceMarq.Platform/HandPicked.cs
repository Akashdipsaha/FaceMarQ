namespace FaceMarq.Platform;

/// <summary>People who are on a terminal, or not, against what their unit says.</summary>
/// <param name="Kept">On the terminal although their unit does not punch there: sent by hand, or found on it.</param>
/// <param name="Left">Not on the terminal although they would belong there.</param>
public sealed record HandPicked(int[] Kept, int[] Left)
{
    public static readonly HandPicked None = new([], []);
    /// <summary>The setting it is stored in.</summary>
    public static string Key(int terminal) => $"terminals.picked.{terminal}";
}
