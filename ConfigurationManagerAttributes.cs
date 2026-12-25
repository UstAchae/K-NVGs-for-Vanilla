namespace KNvgsVanilla;

// Read by name by BepInEx ConfigurationManager (the F12 window). Only the fields used here are declared.
internal sealed class ConfigurationManagerAttributes
{
    // Place within the section; higher comes first.
    public int? Order;
    public System.Action<BepInEx.Configuration.ConfigEntryBase>? CustomDrawer;   // draws the setting's value itself
    public bool? Browsable;   // false: kept in the config file, not shown in F12
    public string? DispName;  // the name shown in F12 in place of the key
    public bool? ReadOnly;    // shown, not changeable
    public string? Category;  // the group shown in F12 in place of the section
    public string? Description;   // the description shown in F12
}
