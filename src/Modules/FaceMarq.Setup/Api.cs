namespace FaceMarq.Setup.Api;

public sealed record ListRow(int Id, string Code, string Name, bool Archived, int People);
public sealed record ListInput(string? Code, string? Name, bool Archived);
