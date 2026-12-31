using FaceMarq.Faces.Api;

namespace FaceMarq.Faces;

internal static class Consents
{
    public const string Version = ConsentWords.Version;
    public static readonly ConsentTexts Texts = new(Version, [.. ConsentWords.All.Select(w => new ConsentText(w.Language, w.Name, w.Title, w.Points, w.Agree))]);

    public static bool Knows(string? language) => ConsentWords.Knows(language);
}
