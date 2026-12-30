using System.Text;
using FaceMarq.Terminals.Link;

namespace FaceMarq.Tests;

public class LinkWireTests
{
    private static byte[] Bytes(string s) => Encoding.UTF8.GetBytes(s);
    private static string Text(byte[] b) => Encoding.UTF8.GetString(b);

    [Theory]
    [InlineData("12345678", "7656417C58303E1B547A5B5E526E7E")]
    [InlineData("00000000", "775446705D36391355785C52576879")]
    [InlineData("1234", "7656417C6D664923547A5B5E673809")]
    public void The_password_scrambles_as_terminals_expect(string password, string expected) => Assert.Equal(expected, Convert.ToHexString(Cipher.Apply(Bytes("GetDeviceInfo()"), Cipher.Key(password))));

    [Fact]
    public void Scrambling_twice_gives_the_message_back()
    {
        var key = Cipher.Key("4711");
        Assert.Equal("Quit()", Text(Cipher.Apply(Cipher.Apply(Bytes("Quit()"), key), key)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("4711")]
    public void Messages_survive_any_way_of_cutting_them(string? password)
    {
        var key = Cipher.Key(password);
        string[] sent = ["PostRecord(sn=\"1\")", "Record(id=\"7\" name=\"A) (B\" photo=\"abc\r\ndef\")", "{\"COMMAND\":\"X\",\"PARAM\":{\"a\":\"}{\\\"\"}}", "Quit()"];
        for (var size = 1; size < 40; size++)
        {
            var reader = new MessageReader(key);
            List<string> got = [];
            // each message is scrambled from the beginning of the key, and terminals wait for the answer in between
            foreach (var chunk in sent.SelectMany(m => Cipher.Apply(Bytes(m), key).Chunk(size))) got.AddRange(reader.Feed(chunk).Select(Text));
            Assert.Equal(sent, got);
            Assert.False(reader.Pending);
        }
    }

    [Fact]
    public void Two_messages_in_one_piece_are_told_apart() => Assert.Equal(2, new MessageReader().Feed(Bytes("GetRequest(sn=\"1\")\r\nQuit()")).Count);

    [Fact]
    public void Noise_is_refused() => Assert.Throws<WireException>(() => new MessageReader().Feed([0xff, 0x00, 0x12, 0x80, 0x03]));

    [Fact]
    public void A_message_without_end_is_refused()
    {
        var reader = new MessageReader { Limit = 1000 };
        Assert.Throws<WireException>(() => { for (var i = 0; i < 100; i++) reader.Feed(Bytes(i == 0 ? "Record(photo=\"" : new string('A', 100))); });
    }

    [Fact]
    public void A_record_is_read_with_its_picture()
    {
        var m = Fa.Read("Record(time=\"2026-01-31 08:59:58\" id=\"1001\" name=\"RAVI (GATE)\" status=\"0\"\r\nphoto=\"/9j/\r\nAA==\")");
        Assert.Equal("Record", m.Word);
        Assert.Equal("1001", m["id"]);
        Assert.Equal("RAVI (GATE)", m["name"]);
        Assert.Equal("/9j/AA==", m["photo"]!.ReplaceLineEndings(""));
    }

    [Fact]
    public void Stored_punches_come_as_separate_records()
    {
        var m = Fa.Read("Return(result=\"success\" dev_id=\"1\" total=\"2\"\r\ntime=\"2026-01-31 08:00:00\" id=\"1\" name=\"A\"\r\ntime=\"2026-01-31 09:00:00\" id=\"2\" name=\"B\"\r\n)");
        Assert.True(m.Succeeded);
        Assert.Equal(["1", "2"], m.Records().Select(r => r["id"]));
    }

    [Fact]
    public void Names_fill_the_field_and_never_end_the_message()
    {
        Assert.Equal(Fa.NameBytes, Charsets.Gbk.GetByteCount(Fa.Name("Ravi", "1001")));
        Assert.Equal(Fa.NameBytes, Charsets.Gbk.GetByteCount(Fa.Name("Somebody With A Very Long Name", "1001")));
        Assert.DoesNotContain('"', Fa.Name("Ra\"vi", "1001"));
    }

    [Fact]
    public void A_json_punch_is_read()
    {
        var p = RawPunch.From(LinkMessage.Read(Bytes("{\"COMMAND\":\"RecogniseResult\",\"PARAM\":{\"sn\":\"1\",\"id\":\"42\",\"name\":\"X\",\"time\":\"2026-01-31 08:00:00\",\"score\":\"0.8\",\"pass\":0}}")));
        Assert.Equal(("42", "2026-01-31 08:00:00", false), (p.Number, p.Time, p.Recognised));
    }
}
