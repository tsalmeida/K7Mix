namespace K7Mix.Core;

/// <summary>The three ways a tape is looked at while it plays. A click on one shows the next.</summary>
public enum TapeFace
{
    /// <summary>Its plastic case, front and back.</summary>
    Case,
    /// <summary>The cassette, its reels turning.</summary>
    Tape,
    /// <summary>The Walkman playing it.</summary>
    Walkman,
}

public static class TapeFaces
{
    /// <summary>Case, tape, Walkman and round again. A build without the Walkman's picture has the first two.</summary>
    public static TapeFace Next(this TapeFace face, bool walkman) => face switch
    {
        TapeFace.Case => TapeFace.Tape,
        TapeFace.Tape when walkman => TapeFace.Walkman,
        _ => TapeFace.Case,
    };
}
