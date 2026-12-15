using System.Numerics;

using Vision.Desktop.Gestures;

namespace Vision.Desktop.Tests;

public class HandSealRecognizerTests
{
    private readonly record struct Finger(double Length, double Angle);

    /// <summary>
    /// Builds a hand from the same features the recognizer measures. Angles are degrees from straight up
    /// (positive = to the right); lengths are MCP-to-tip distance in units of the wrist-to-middle-knuckle size.
    /// </summary>
    private static HandPose Hand(double palmUp, double palmWidth, Finger index, Finger middle, Finger ring, Finger pinky, double size = 100)
    {
        var points = new Vector2[21];
        var wrist = new Vector2(600, 600);
        double a = palmUp * Math.PI / 180;
        var up = new Vector2((float)Math.Sin(a), (float)-Math.Cos(a));
        var right = new Vector2((float)Math.Cos(a), (float)Math.Sin(a));

        points[0] = wrist;
        points[9] = wrist + up * (float)size;
        points[5] = points[9] - right * (float)(palmWidth * size * 0.5);
        points[13] = points[9] + right * (float)(palmWidth * size * 0.2);
        points[17] = points[9] + right * (float)(palmWidth * size * 0.5);

        Vector2 Tip(Vector2 mcp, Finger f)
        {
            double r = f.Angle * Math.PI / 180;
            return mcp + new Vector2((float)Math.Sin(r), (float)-Math.Cos(r)) * (float)(f.Length * size);
        }

        points[8] = Tip(points[5], index);
        points[12] = Tip(points[9], middle);
        points[16] = Tip(points[13], ring);
        points[20] = Tip(points[17], pinky);
        // Remaining joints are not used by the recognizer; keep them plausible.
        foreach (int i in new[] { 1, 2, 3, 4, 6, 7, 10, 11, 14, 15, 18, 19 })
            points[i] = Vector2.Lerp(wrist, points[9], 0.5f);
        return new HandPose(points, 0.9f, 0.5f);
    }

    private static Finger F(double length, double angle = 0) => new(length, angle);

    // Reference clip, frames 58-62: palm upright, all fingers long and vertical (prayer grip).
    private static HandPose PrayerTiger() => Hand(-14, 0.46, F(1.10, 5), F(1.28, -1), F(1.19, -3), F(0.98, -6));

    // Reference clip, second reading of the same frames: fingers interlocked and pointing sideways.
    private static HandPose InterlockedTiger() => Hand(-5, 0.52, F(1.18, -7), F(0.88, -68), F(0.98, -84), F(0.85, -79));

    // Reference clip frame 48: pointing at the camera.
    private static HandPose Pointing() => Hand(72, 0.65, F(1.09, 60), F(0.86, 56), F(0.33, 52), F(0.23, 55));

    private static HandPose OpenPalm(double palmUp = 0) =>
        Hand(palmUp, 0.82, F(1.0, -14), F(1.15, 0), F(1.05, 9), F(0.85, 18));

    private static HandPose Fist() => Hand(0, 0.7, F(0.35, 20), F(0.4, 10), F(0.38, 5), F(0.3, 0));

    private static HandPose OneMoment() => Hand(0, 0.6, F(1.1, 2), F(0.4, 15), F(0.35, 10), F(0.3, 5));

    private static HandPose Wave() => Hand(40, 0.85, F(1.0, 25), F(1.15, 40), F(1.05, 50), F(0.85, 60));

    private static HandPose HandAtChinSideways() => Hand(85, 0.6, F(1.0, 85), F(1.1, 88), F(1.0, 92), F(0.8, 95));

    private static bool Tiger(HandPose hand, double sensitivity = 0.5) =>
        new HandSealRecognizer { Seal = SealKind.Tiger, Sensitivity = sensitivity }.Matches([hand]);

    [Theory]
    [InlineData(0.0)]
    [InlineData(0.5)]
    [InlineData(1.0)]
    public void Tiger_PrayerGrip_IsRecognised_AtEverySensitivity(double sensitivity) =>
        Assert.True(Tiger(PrayerTiger(), sensitivity));

    [Fact]
    public void Tiger_InterlockedReading_IsRecognised() => Assert.True(Tiger(InterlockedTiger()));

    [Fact]
    public void Tiger_IsFoundWhenEitherReadingOfTheSameHandMatches()
    {
        // The seal service passes the tracked reading and a fresh one; one wrong reading must not hide the seal.
        var wrongReading = Hand(-30, 0.85, F(1.28, -114), F(1.28, -110), F(1.2, -105), F(0.99, -100));
        var recognizer = new HandSealRecognizer { Seal = SealKind.Tiger };

        Assert.False(recognizer.Matches([wrongReading]));
        Assert.True(recognizer.Matches([wrongReading, InterlockedTiger()]));
    }

    [Theory]
    [InlineData("pointing")]
    [InlineData("open palm")]
    [InlineData("fist")]
    [InlineData("one moment")]
    [InlineData("wave")]
    [InlineData("hand at chin")]
    public void Tiger_RejectsOrdinaryGestures(string gesture)
    {
        var hand = gesture switch
        {
            "pointing" => Pointing(),
            "open palm" => OpenPalm(),
            "fist" => Fist(),
            "one moment" => OneMoment(),
            "wave" => Wave(),
            _ => HandAtChinSideways(),
        };

        // Even at the most permissive setting an ordinary gesture must not trigger the effect.
        Assert.False(Tiger(hand, 1.0), gesture);
    }

    [Fact]
    public void Tiger_RejectsUprightPointing_WithCurledFingers() =>
        Assert.False(Tiger(Hand(0, 0.55, F(1.2, 0), F(0.45, 12), F(0.4, 8), F(0.3, 5)), 1.0));

    [Fact]
    public void Tiger_RejectsNoHands() =>
        Assert.False(new HandSealRecognizer().Matches([]));

    [Fact]
    public void OpenPalms_NeedsTwoUprightOpenHands()
    {
        var recognizer = new HandSealRecognizer { Seal = SealKind.OpenPalms };

        Assert.True(recognizer.Matches([OpenPalm(-5), OpenPalm(5)]));
        Assert.False(recognizer.Matches([OpenPalm()]));
        Assert.False(recognizer.Matches([OpenPalm(), Fist()]));
        Assert.False(recognizer.Matches([Pointing(), Wave()]));
    }

    [Fact]
    public void OpenPalms_IsNotTheTigerSeal() =>
        Assert.False(Tiger(OpenPalm()));

    [Fact]
    public void Custom_RecordedPose_MatchesItself_AndNotAnotherPose()
    {
        var recognizer = new HandSealRecognizer { Seal = SealKind.Custom, Sensitivity = 0.5 };
        Assert.False(recognizer.Matches([Fist()])); // nothing recorded yet

        Assert.True(recognizer.RecordCustom([Fist()]));
        Assert.True(recognizer.Matches([Fist()]));
        Assert.False(recognizer.Matches([OpenPalm()]));
        Assert.False(recognizer.Matches([Pointing()]));
    }

    [Fact]
    public void Custom_Template_SurvivesSerialisation()
    {
        var recognizer = new HandSealRecognizer { Seal = SealKind.Custom };
        recognizer.RecordCustom([OneMoment()]);
        var text = recognizer.Template!.Serialize();

        var restored = new HandSealRecognizer { Seal = SealKind.Custom, Template = HandSealRecognizer.CustomTemplate.Deserialize(text) };
        Assert.True(restored.Matches([OneMoment()]));
        Assert.False(restored.Matches([OpenPalm()]));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("1,2,3")]
    [InlineData("a,b,c,d,e,f,g,h,i,j,k")]
    public void Custom_Template_RejectsGarbage(string? text) =>
        Assert.Null(HandSealRecognizer.CustomTemplate.Deserialize(text));

    [Fact]
    public void Custom_NoHand_CannotBeRecorded() =>
        Assert.False(new HandSealRecognizer().RecordCustom([]));
}
