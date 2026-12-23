using System.Globalization;
using System.Reflection;

namespace FullArtSpire;

// BaseLib's tickbox binds to a static bool PropertyInfo and only reads and writes
// it. This stands in for one per pack or card, backed by a list setting, so the
// switches reuse BaseLib's own control, styling and save-on-change.
internal abstract class ToggleProperty : PropertyInfo
{
    // Also the option row's node name: Godot names cannot contain '.'.
    protected ToggleProperty(string name) => Name = name.Replace('.', '_');

    protected abstract bool IsOn { get; set; }

    public override string Name { get; }
    public override Type PropertyType => typeof(bool);
    public override PropertyAttributes Attributes => PropertyAttributes.None;
    public override bool CanRead => true;
    public override bool CanWrite => true;
    public override Type DeclaringType => typeof(FullArtModConfig);
    public override Type ReflectedType => typeof(FullArtModConfig);

    public override object GetValue(object? obj, BindingFlags invokeAttr, Binder? binder, object?[]? index, CultureInfo? culture)
        => IsOn;

    public override void SetValue(object? obj, object? value, BindingFlags invokeAttr, Binder? binder, object?[]? index, CultureInfo? culture)
        => IsOn = value is true;

    public override MethodInfo[] GetAccessors(bool nonPublic) => Array.Empty<MethodInfo>();
    public override MethodInfo? GetGetMethod(bool nonPublic) => null;
    public override MethodInfo? GetSetMethod(bool nonPublic) => null;
    public override ParameterInfo[] GetIndexParameters() => Array.Empty<ParameterInfo>();
    public override object[] GetCustomAttributes(bool inherit) => Array.Empty<object>();
    public override object[] GetCustomAttributes(Type attributeType, bool inherit) => (object[])Array.CreateInstance(attributeType, 0);
    public override bool IsDefined(Type attributeType, bool inherit) => false;
}

// On unless FullArtModConfig.DisabledPacks lists the pack.
internal sealed class PackToggleProperty : ToggleProperty
{
    private readonly string _packId;

    internal PackToggleProperty(string packId) : base("Pack_" + packId) => _packId = packId;

    protected override bool IsOn
    {
        get => !FullArtModConfig.DisabledPackIds().Contains(_packId);
        set => FullArtModConfig.SetPackEnabled(_packId, value);
    }
}

// On unless FullArtModConfig.DisabledCards lists the card's runtime model.
internal sealed class CardToggleProperty : ToggleProperty
{
    private readonly string _runtimeModel;

    internal CardToggleProperty(string runtimeModel) : base("Card_" + runtimeModel) => _runtimeModel = runtimeModel;

    protected override bool IsOn
    {
        get => !FullArtModConfig.DisabledCardModels().Contains(_runtimeModel);
        set => FullArtModConfig.SetCardEnabled(_runtimeModel, value);
    }
}
