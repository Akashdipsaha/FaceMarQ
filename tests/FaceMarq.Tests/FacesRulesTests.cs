using FaceMarq.Faces;

namespace FaceMarq.Tests;

/// <summary>The rules by which the server believes a kiosk: who it was, and when.</summary>
public class FacesRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 27, 3, 0, 0, TimeSpan.Zero);

    /// <summary>A direction in space: the more of the second axis, the less like the first.</summary>
    private static float[] Face(int axis, int other = 0, double part = 0)
    {
        var v = new float[Vectors.Length];
        v[axis] = (float)Math.Sqrt(1 - part * part);
        if (part != 0) v[other] = (float)part;
        return v;
    }

    [Fact]
    public void Vectors_survive_the_way_to_the_server()
    {
        var v = Face(3, 7, 0.6);
        Assert.Equal(v, Vectors.Read(Convert.ToBase64String(Vectors.Bytes(v))));
        Assert.Equal(1f, Vectors.Alike(v, v), 5);
        Assert.Equal(0.8f, Vectors.Alike(v, Face(3)), 5);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("no base64")]
    [InlineData("AAAA")]
    public void What_is_no_vector_is_refused(string? text) => Assert.Null(Vectors.Read(text));

    [Fact]
    public void Vectors_of_wrong_length_or_with_broken_numbers_are_refused()
    {
        string Text(float[] v) => Convert.ToBase64String(Vectors.Bytes(v));
        Assert.Null(Vectors.Read(Text(new float[Vectors.Length])));
        Assert.Null(Vectors.Read(Text([.. Face(1).Select(x => x * 3)])));
        Assert.Null(Vectors.Read(Text([.. Face(1), 0f])));
        var broken = Face(1);
        broken[5] = float.NaN;
        Assert.Null(Vectors.Read(Text(broken)));
    }

    [Fact]
    public void The_best_picture_of_each_person_counts()
    {
        var ranked = Matching.Rank(Face(0), [new(1, 10, Face(0, 1, 0.9)), new(2, 20, Face(0, 1, 0.8)), new(3, 10, Face(0, 1, 0.1))]);
        Assert.Equal([10, 20], ranked.Select(h => h.EmployeeId));
        Assert.True(ranked[0].Score > 0.99f);
    }

    [Fact]
    public void Somebody_is_believed_only_when_alike_and_clearly_ahead_of_everybody_else()
    {
        KnownFace me = new(1, 10, Face(0, 1, 0.5)), far = new(2, 20, Face(5)), twin = new(3, 30, Face(0, 1, 0.53));
        Assert.Equal(Verdict.Same, Matching.Judge(Face(0), 10, [me, far], 0.42f).Verdict);
        Assert.Equal(Verdict.SomebodyElseIsCloser, Matching.Judge(Face(0), 10, [me, twin], 0.42f).Verdict);
        Assert.Equal(Verdict.NotAlikeEnough, Matching.Judge(Face(0), 20, [me, far], 0.42f).Verdict);
        // a person of another unit, or whose face was removed, is not among the faces of this terminal
        Assert.Equal(Verdict.NotAlikeEnough, Matching.Judge(Face(0), 99, [me, far], 0.42f).Verdict);
        Assert.Equal(Verdict.NotAlikeEnough, Matching.Judge(Face(0), 10, [], 0.42f).Verdict);
        // nobody else there to be mixed up with
        Assert.Equal(Verdict.Same, Matching.Judge(Face(0), 10, [me], 0.42f).Verdict);
    }

    [Fact]
    public void The_clock_of_the_device_is_corrected()
    {
        var hour = TimeSpan.FromHours(1);
        // the device is three hours ahead and sends what happened an hour ago
        var m = DeviceTime.Of(Now + 2 * hour, sure: true, Now + 3 * hour, Now);
        Assert.Equal(Now - hour, m.At);
        Assert.Null(m.Doubt);
        Assert.Equal(Now - hour, DeviceTime.Of(Now - 2 * hour, true, Now - hour, Now).At);
    }

    [Fact]
    public void A_clock_that_was_never_checked_and_is_wrong_needs_a_look()
    {
        var hour = TimeSpan.FromHours(3);
        var m = DeviceTime.Of(Now + hour, sure: false, Now + hour, Now);
        Assert.Equal(Now, m.At);
        Assert.Contains("3 hours ahead", m.Doubt);
        Assert.Null(DeviceTime.Of(Now.AddMinutes(-5), sure: false, Now.AddSeconds(90), Now).Doubt);
    }

    [Fact]
    public void Nobody_punches_in_the_future_or_weeks_ago_unnoticed()
    {
        Assert.Equal(new Moment(Now, null), DeviceTime.Of(Now.AddSeconds(30), true, Now, Now));
        var ahead = DeviceTime.Of(Now.AddHours(2), true, Now, Now);
        Assert.Equal(Now, ahead.At);
        Assert.NotNull(ahead.Doubt);
        Assert.Contains("40 days", DeviceTime.Of(Now.AddDays(-40), true, Now, Now).Doubt);
    }

    [Fact]
    public void A_pairing_code_works_once_and_not_for_long()
    {
        var time = new Hands(Now);
        var pairing = new Pairing(time);
        var (code, until) = pairing.Make(7);
        Assert.Matches("^[0-9]{8}$", code);
        Assert.Equal(Now.AddMinutes(15), until);
        Assert.Equal(7, pairing.Take($"{code[..4]} {code[4..]}"));
        Assert.Null(pairing.Take(code));

        var old = pairing.Make(7).Code;
        var fresh = pairing.Make(7).Code;
        Assert.Null(pairing.Take(old));
        time.Now = Now.AddMinutes(16);
        Assert.Null(pairing.Take(fresh));
        Assert.Null(pairing.Take(null));
    }

    [Fact]
    public void Guessing_ends_after_a_few_attempts()
    {
        var time = new Hands(Now);
        var attempts = new Attempts(time);
        for (var i = 0; i < 5; i++) Assert.True(attempts.Allow("pin:1", 5));
        Assert.False(attempts.Allow("pin:1", 5));
        Assert.True(attempts.Allow("pin:2", 5));
        time.Now = Now.AddMinutes(16);
        Assert.True(attempts.Allow("pin:1", 5));
    }

    [Fact]
    public void The_permission_text_exists_in_three_languages_with_the_same_points()
    {
        Assert.Equal(["en", "hi", "bn"], Consents.Texts.Languages.Select(l => l.Language));
        Assert.All(Consents.Texts.Languages, l => Assert.Equal(Consents.Texts.Languages[0].Points.Count, l.Points.Count));
        Assert.False(Consents.Knows("fr"));
        Assert.False(Consents.Knows(null));
    }

    private sealed class Hands(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
