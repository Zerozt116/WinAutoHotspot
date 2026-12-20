using WinAutoHotspot.Core.Models;
using WinAutoHotspot.Core.Validation;
using Xunit;

namespace WinAutoHotspot.Core.Tests;

public sealed class ApConfigValidatorTests
{
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void RejectsEmptyOrWhitespaceSsid(string ssid)
    {
        var result = ApConfigValidator.Validate(new ApCredentials(ssid, "12345678"));
        Assert.False(result.IsValid);
        Assert.Contains("热点名称", result.ErrorMessage);
    }

    [Fact]
    public void Accepts1To32ByteAsciiSsid()
    {
        Assert.True(ApConfigValidator.Validate(new ApCredentials("A", "12345678")).IsValid);
        Assert.True(ApConfigValidator.Validate(new ApCredentials(new string('A', 32), "12345678")).IsValid);
        Assert.False(ApConfigValidator.Validate(new ApCredentials(new string('A', 33), "12345678")).IsValid);
    }

    [Fact]
    public void ValidatesChineseSsidByUtf8ByteCount()
    {
        var tenChinese = "一二三四五六七八九十"; // 30 UTF-8 bytes
        var elevenChinese = "一二三四五六七八九十一"; // 33 UTF-8 bytes

        Assert.Equal(30, ApConfigValidator.GetSsidByteCount(tenChinese));
        Assert.Equal(33, ApConfigValidator.GetSsidByteCount(elevenChinese));

        Assert.True(ApConfigValidator.Validate(new ApCredentials(tenChinese, "12345678")).IsValid);
        var tooLong = ApConfigValidator.Validate(new ApCredentials(elevenChinese, "12345678"));
        Assert.False(tooLong.IsValid);
        Assert.Contains("32", tooLong.ErrorMessage);
    }

    [Theory]
    [InlineData("1234567")]
    [InlineData("")]
    public void RejectsPasswordShorterThan8Characters(string password)
    {
        var result = ApConfigValidator.Validate(new ApCredentials("MyHotspot", password));
        Assert.False(result.IsValid);
        Assert.Contains("8", result.ErrorMessage);
    }

    [Fact]
    public void RejectsPasswordLongerThan63Characters()
    {
        var valid63 = new string('p', 63);
        var invalid64 = new string('p', 64);

        Assert.True(ApConfigValidator.Validate(new ApCredentials("MyHotspot", valid63)).IsValid);
        Assert.False(ApConfigValidator.Validate(new ApCredentials("MyHotspot", invalid64)).IsValid);
    }

    [Theory]
    [InlineData("密码123456")]
    [InlineData("pass\tword1")]
    [InlineData("pass\nword1")]
    public void RejectsNonPrintableAsciiPasswords(string password)
    {
        var result = ApConfigValidator.Validate(new ApCredentials("MyHotspot", password));
        Assert.False(result.IsValid);
        Assert.Contains("ASCII", result.ErrorMessage);
    }

    [Fact]
    public void AcceptsPrintableAsciiPasswordIncludingSpaceAndSymbols()
    {
        var result = ApConfigValidator.Validate(new ApCredentials("MyHotspot", "Abc!@# 123~"));
        Assert.True(result.IsValid);
    }
}
