namespace Heimdall.FalconBms
{
    /// <summary>Represents a simulator callback command entry parsed from a Falcon BMS <c>.key</c> file.</summary>
    /// <param name="Callback">BMS internal callback identifier.</param>
    /// <param name="SoundId">Associated cockpit sound identifier.</param>
    /// <param name="Description">Human-readable command label from the quoted description column.</param>
    /// <param name="Section">Containing section heading (for example, <c>2.04 MANUAL TRIM PANEL</c>).</param>
    /// <param name="KeyScancodeToken">Raw keyboard scancode token (or <c>0XFFFFFFFF</c> when unbound on keyboard).</param>
    /// <param name="ModifierBits">Keyboard modifier bitmask (Shift=1, Ctrl=2, Alt=4).</param>
    public sealed record FalconBmsCatalogCommand(
        string Callback,
        int SoundId,
        string Description,
        string Section,
        string KeyScancodeToken,
        int ModifierBits);
}
