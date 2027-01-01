using WowForeverLauncher.Core.Tunnel;

namespace WowForeverLauncher.Core.Tests.Tunnel;

public class JoinCodeTests
{
    public static TheoryData<string> VectorIds()
    {
        var data = new TheoryData<string>();
        foreach (var v in JoinCodeVectors.All)
            data.Add(v.Id);
        return data;
    }

    private static JoinCodeVectors.Vector Vector(string id) => JoinCodeVectors.All.Single(v => v.Id == id);

    [Theory]
    [MemberData(nameof(VectorIds))]
    public void Encode_matches_the_original_launcher_byte_for_byte(string id)
    {
        var vector = Vector(id);
        Assert.Equal(vector.Code, vector.Input.Encode());
    }

    [Theory]
    [MemberData(nameof(VectorIds))]
    public void Decode_reads_codes_made_by_the_original_launcher(string id)
    {
        var v = Vector(id);
        var code = JoinCode.Decode(v.Code);

        Assert.NotNull(code);
        Assert.Equal(v.Address, code.Address);
        Assert.Equal(v.Lan, code.Lan);
        Assert.Equal(v.Vpn, code.Vpn);
        Assert.Equal(v.Tunnel, code.Tunnel);
        Assert.Equal(v.Token, code.Token);
        Assert.Equal(v.AllWays, code.AllWays);
        Assert.Equal(v.CaHashHex, Convert.ToHexString(code.CaHash));
        Assert.Equal(v.Name, code.Name);
        Assert.Equal(v.PublicKey, code.PublicKey);
        Assert.Equal(v.RegionGroup, code.RegionGroup);
    }

    [Theory]
    [MemberData(nameof(VectorIds))]
    public void Decoded_code_encodes_to_the_same_text(string id)
    {
        var v = Vector(id);
        Assert.Equal(v.Code, JoinCode.Decode(v.Code)!.Encode());
    }

    [Fact]
    public void Long_name_is_cut_at_40_bytes_on_a_character_boundary()
    {
        var name = JoinCode.Decode(Vector("LongUtf8Name").Code)!.Name;

        Assert.Equal(new string('x', 39), name[..39]);
        Assert.True(System.Text.Encoding.UTF8.GetByteCount(name) <= JoinCode.MaxNameBytes);
        Assert.DoesNotContain('\uFFFD', name);
    }

    [Fact]
    public void Decode_accepts_the_ways_people_retype_a_code()
    {
        var expected = Vector("IpOnly");
        var mangled = expected.Code.ToLowerInvariant().Replace('-', ' ').Replace('0', 'o').Replace('1', 'l');

        Assert.Equal(expected.Address, JoinCode.Decode(mangled)!.Address);
        Assert.Equal(expected.Address, JoinCode.Decode("  " + expected.Code + "\n")!.Address);
        Assert.Equal(expected.Address, JoinCode.Decode(expected.Code.Replace("WFB-", ""))!.Address);
    }

    [Fact]
    public void Decode_rejects_a_flipped_character()
    {
        var code = Vector("IpOnly").Code;
        var last = code[^1] == '0' ? '1' : '0';

        Assert.Null(JoinCode.Decode(code[..^1] + last));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("hello")]
    [InlineData("WFB-")]
    [InlineData("203.0.113.7")]
    [InlineData("WFB-U0000-00000")]
    public void Decode_rejects_text_that_is_not_a_code(string? text) => Assert.Null(JoinCode.Decode(text));

    public static TheoryData<string, string> InvalidCodes()
    {
        var data = new TheoryData<string, string>();
        foreach (var (what, code) in JoinCodeVectors.Invalid)
            data.Add(what, code);
        return data;
    }

    [Theory]
    [MemberData(nameof(InvalidCodes))]
    public void Decode_rejects_the_structures_the_original_rejects(string what, string code)
    {
        _ = what;
        Assert.Null(JoinCode.Decode(code));
    }

    [Fact]
    public void Decode_matches_the_original_on_hand_built_valid_codes()
    {
        foreach (var (what, text, address, name) in JoinCodeVectors.Crafted)
        {
            var code = JoinCode.Decode(text);
            Assert.True(code != null, what);
            Assert.Equal(address, code.Address);
            Assert.Equal(name, code.Name);
        }
    }

    private static byte[] CaHash => new byte[16];

    [Theory]
    [InlineData("quick-fox", "0123456789abcdef012")]
    [InlineData("quick-fox", "0123456789ABCDEF0123")]
    [InlineData("-fox", "0123456789abcdef0123")]
    [InlineData("Fox", "0123456789abcdef0123")]
    public void Encode_refuses_a_bad_tunnel(string label, string token) =>
        Assert.Throws<ArgumentException>(() => new JoinCode { Tunnel = label, Token = token, CaHash = CaHash }.Encode());

    [Fact]
    public void Encode_refuses_unusable_input()
    {
        Assert.Throws<ArgumentException>(() => new JoinCode { Address = null, CaHash = CaHash }.Encode());
        Assert.Throws<ArgumentException>(() => new JoinCode { Address = new string('a', 254), CaHash = CaHash }.Encode());
        Assert.Throws<ArgumentException>(() => new JoinCode { Address = "1.2.3.4", CaHash = new byte[3] }.Encode());
        Assert.Throws<ArgumentException>(() => new JoinCode { Address = "1.2.3.4", CaHash = CaHash, PublicKey = "zz" }.Encode());
        Assert.Throws<ArgumentException>(() => new JoinCode { Address = "1.2.3.4", CaHash = CaHash, RegionGroup = 9 }.Encode());
    }

    [Fact]
    public void Round_trips_arbitrary_fields()
    {
        var input = new JoinCode
        {
            AllWays = true,
            Address = "mc.example.com",
            Lan = "10.0.0.5",
            Vpn = "26.1.2.3",
            Tunnel = "zz9",
            Token = "00ff00ff00ff00ff00ff",
            Name = "Ünïcode ✓ name",
            RegionGroup = 3,
            PublicKey = new string('A', 64),
            CaHash = Enumerable.Range(1, 16).Select(i => (byte)i).ToArray(),
        };

        var back = JoinCode.Decode(input.Encode())!;

        Assert.Equal(input.Address, back.Address);
        Assert.Equal(input.Lan, back.Lan);
        Assert.Equal(input.Vpn, back.Vpn);
        Assert.Equal(input.Tunnel, back.Tunnel);
        Assert.Equal(input.Token, back.Token);
        Assert.Equal(input.Name, back.Name);
        Assert.Equal(input.RegionGroup, back.RegionGroup);
        Assert.Equal(input.PublicKey, back.PublicKey);
        Assert.Equal(input.CaHash, back.CaHash);
        Assert.True(back.AllWays);
    }

    [Fact]
    public void WithColons_groups_hex_pairs() => Assert.Equal("AA:BB:CC", JoinCode.WithColons("AABBCC"));

    [Fact]
    public void Base32_uses_the_original_alphabet_without_padding()
    {
        Assert.Equal("00", JoinCode.Base32Encode([0]));
        Assert.Equal("ZW", JoinCode.Base32Encode([0xFF]));
        Assert.Equal(new byte[] { 0xFF, 0x00, 0xAB }, JoinCode.Base32Decode(JoinCode.Base32Encode([0xFF, 0x00, 0xAB])));
    }
}
