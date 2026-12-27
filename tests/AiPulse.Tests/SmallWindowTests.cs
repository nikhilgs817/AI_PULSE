using Xunit;
using static AiPulse.SmallWindow;

namespace AiPulse.Tests;

public sealed class SmallWindowTests
{
    static readonly Rect Screen = new() { Left = 0, Top = 0, Right = 2560, Bottom = 1392 };
    static Rect At(int left, int top, int width, int height) => new() { Left = left, Top = top, Right = left + width, Bottom = top + height };

    [Fact]
    public void AWindowKeepsTheEdgeItIsNearest()
    {
        Assert.Equal(At(1908, 12, 640, 300), Stretch(At(1548, 12, 1000, 700), Screen, -360, -400));
        Assert.Equal(At(20, 12, 640, 300), Stretch(At(20, 12, 1000, 700), Screen, -360, -400));
    }

    [Fact]
    public void AWindowStaysOnItsScreen()
    {
        Assert.Equal(At(2260, 878, 300, 514), Fit(At(2400, 1200, 300, 514), Screen));
        Assert.Equal(At(0, 0, 2560, 1392), Fit(At(-50, -50, 4000, 3000), Screen));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Inbox")]
    [InlineData("0123456789abcdef0123456789abcdeZ")]
    public void OnlyAOneTimeNameIsAccepted(string id) =>
        Assert.Throws<InvalidDataException>(() => Apply(id, Change.Compact, 0, 0));

    [Fact]
    public void AnUnknownWindowIsLeftAlone() => Assert.False(Apply(new string('a', 32), Change.Size, 100, 100));
}
