using System;

namespace MyApps;

/// <summary>
/// What a press on the button of the menu does: open and close in turn, however fast. Pressing it can take the keyboard from the menu,
/// which then goes by itself before the click arrives. So it is decided when the press begins: a menu that was there then only closes.
/// </summary>
/// <param name="isOpen">Also true while the menu still comes up, and false from the moment it goes.</param>
/// <param name="lost">When the menu went because it lost the keyboard, in the time of the system's messages.</param>
sealed class Door(Func<bool> isOpen, Func<int?> lost, Action open, Action close)
{
    bool? closes;
    /// <param name="at">The time of the press itself, which can be a little earlier than now.</param>
    public void Down(int at) => closes = isOpen() || lost() is { } l && unchecked(l - at) >= -30;
    /// <summary>The pointer left the button before it was let go.</summary>
    public void Cancel() => closes = null;
    public void Up() { var c = closes ?? isOpen(); closes = null; if (c) close(); else open(); }
    /// <summary>From a screen reader: there is no press that began earlier.</summary>
    public void Invoke(int now) { if (isOpen() || lost() is { } l && unchecked(now - l) is >= 0 and < 300) close(); else open(); }
}
