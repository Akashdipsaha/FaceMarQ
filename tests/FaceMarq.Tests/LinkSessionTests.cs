using System.Text;
using FaceMarq.Data;
using FaceMarq.Terminals;
using FaceMarq.Terminals.Link;

namespace FaceMarq.Tests;

public class LinkSessionTests
{
    private sealed class Desk : ILinkDesk
    {
        public List<RawPunch> Stored { get; } = [];
        public List<string> Log { get; } = [];
        public Queue<Order> Work { get; } = [];
        public bool Broken { get; set; }
        public Task<Caller?> Meet(string serial, TerminalFamily family, string address) => Task.FromResult(serial == "1" ? new Caller(1, serial, family) : null);
        public Task Store(Caller who, IReadOnlyList<RawPunch> punches) { if (Broken) throw new IOException("no database"); Stored.AddRange(punches); return Task.CompletedTask; }
        public Task Enrolled(Caller who, LinkMessage person) { Log.Add($"enrolled {person["id"]}"); return Task.CompletedTask; }
        public Task<Order?> Next(Caller who) => Task.FromResult(Work.TryDequeue(out var o) ? o : null);
        public Task Answered(Caller who, Order order, LinkMessage reply) { Log.Add($"answered {order.JobId} {reply.Succeeded}"); return Task.CompletedTask; }
        public Task Unanswered(Caller who, Order order, string why) { Log.Add($"unanswered {order.JobId}"); return Task.CompletedTask; }
    }

    private static LinkMessage M(string s) => LinkMessage.Read(Encoding.UTF8.GetBytes(s));
    private readonly Desk _desk = new();
    private LinkSession Session() => new(_desk, "test");

    [Fact]
    public async Task A_punch_is_acknowledged_after_it_is_stored()
    {
        var s = Session();
        Assert.Contains("success", (await s.Handle(M("PostRecord(sn=\"1\")"))).Text);
        Assert.Contains("success", (await s.Handle(M("Record(time=\"2026-01-31 08:00:00\" id=\"7\")"))).Text);
        Assert.Equal("7", Assert.Single(_desk.Stored).Number);
        Assert.True((await s.Handle(M("Quit()"))).Close);
    }

    [Fact]
    public async Task Nothing_is_acknowledged_when_it_could_not_be_stored()
    {
        var s = Session();
        await s.Handle(M("PostRecord(sn=\"1\")"));
        _desk.Broken = true;
        await Assert.ThrowsAsync<IOException>(() => s.Handle(M("Record(time=\"2026-01-31 08:00:00\" id=\"7\")")));
    }

    [Theory]
    [InlineData("PostRecord(sn=\"99\")")]
    [InlineData("GetRequest(sn=\"99\")")]
    [InlineData("Record(id=\"7\" time=\"2026-01-31 08:00:00\")")]
    [InlineData("{\"COMMAND\":\"RecogniseResult\",\"PARAM\":{\"sn\":\"99\",\"id\":\"7\"}}")]
    public async Task A_stranger_gets_nothing(string message)
    {
        _desk.Work.Enqueue(new Order(1, new GetInfo()));
        var r = await Session().Handle(M(message));
        Assert.True(r.Close);
        Assert.Null(r.Text);
        Assert.Empty(_desk.Stored);
    }

    [Fact]
    public async Task Commands_are_given_one_at_a_time()
    {
        _desk.Work.Enqueue(new Order(1, new GetInfo()));
        _desk.Work.Enqueue(new Order(2, new DeletePerson(7)));
        var s = Session();
        Assert.StartsWith("GetDeviceInfo", (await s.Handle(M("GetRequest(sn=\"1\")"))).Text);
        await s.Handle(M("Return(result=\"success\")"));
        Assert.StartsWith("DeleteEmployee", (await s.Handle(M("GetRequest(sn=\"1\")"))).Text);
        await s.Handle(M("Return(result=\"failed\" reason=\"unknown id\")"));
        Assert.Null((await s.Handle(M("GetRequest(sn=\"1\")"))).Text);
        Assert.Equal(["answered 1 True", "answered 2 False"], _desk.Log);
    }

    [Fact]
    public async Task A_command_left_open_is_reported()
    {
        _desk.Work.Enqueue(new Order(1, new GetInfo()));
        var s = Session();
        await s.Handle(M("GetRequest(sn=\"1\")"));
        await s.Lost("gone");
        await s.Lost("gone");
        Assert.Equal(["unanswered 1"], _desk.Log);
    }

    [Fact]
    public async Task Json_terminals_always_get_an_answer()
    {
        var r = await Session().Handle(M("{\"COMMAND\":\"GetRequest\",\"PARAM\":{\"sn\":\"1\"}}"));
        Assert.StartsWith("{", r.Text);
        Assert.False(r.Close);
    }
}

public class LinkDifferenceTests
{
    private static readonly DateTimeOffset T = new(2026, 1, 31, 8, 0, 0, TimeSpan.Zero);
    private static readonly HashSet<int> None = [];
    private static Has On(int id, bool face = true, OnTerminal state = OnTerminal.Present) => new(id, state, face, T);

    [Fact]
    public void Only_what_is_missing_is_sent()
    {
        var d = Difference.Between([new(1, T.AddDays(-1)), new(2, T.AddDays(-1)), new(3, null), new(4, T.AddDays(1)), new(5, null)], [On(1), On(3, false), On(4)], None, false);
        Assert.Equal([2, 4], d.SendFace); // 4 has a newer face
        Assert.Equal([5], d.SendName);
        Assert.Empty(d.Remove);
        Assert.False(d.Ask);
    }

    [Fact]
    public void A_face_is_not_sent_back_to_where_it_came_from() => Assert.Empty(Difference.Between([new(1, T.AddDays(1), false, 9)], [On(1)], None, false, 9).SendFace);

    [Fact]
    public void People_with_a_waiting_job_are_left_alone() => Assert.Empty(Difference.Between([new(1, null)], [], new HashSet<int> { 1 }, false).SendName);

    [Fact]
    public void Leavers_go_by_themselves_unless_many_or_new()
    {
        Assert.False(Difference.Between([], [On(1)], None, false).Ask);
        Assert.True(Difference.Between([], [On(1)], None, true).Ask);
        Assert.False(Difference.Between([], [.. Enumerable.Range(1, 20).Select(i => On(i))], None, false).Ask);
        Assert.True(Difference.Between([], [.. Enumerable.Range(1, 21).Select(i => On(i))], None, false).Ask);
    }

    [Fact]
    public void A_terminal_is_new_until_everybody_on_it_belongs_there()
    {
        var day = Difference.Settling + TimeSpan.FromMinutes(1);
        TerminalFacts read = new() { LinkedAt = T, ReadAt = T };
        Assert.True(read.Settles(0, T + day));
        Assert.False(read.Settles(0, T.AddHours(1)));
        Assert.False(read.Settles(1, T.AddDays(90))); // a question nobody answered stays a question
        Assert.False((read with { ReadAt = null }).Settles(0, T + day));
        Assert.False((read with { SettledAt = T }).Settles(0, T + day));
    }

    [Fact]
    public void Somebody_who_withdrew_permission_loses_the_face_there()
    {
        var d = Difference.Between([new(1, T, FaceBarred: true), new(2, T, FaceBarred: true)], [On(1)], None, false);
        Assert.Equal([1], d.Remove);
        Assert.Equal([2], d.SendName);
    }

    [Theory]
    [InlineData(6, 6, 22, true)]
    [InlineData(22, 6, 22, false)]
    [InlineData(2, 20, 6, true)]
    [InlineData(12, 20, 6, false)]
    [InlineData(3, 0, 0, true)]
    public void Alert_hours_may_cross_midnight(int hour, int from, int to, bool within) => Assert.Equal(within, Care.Within(hour, from, to));
}
