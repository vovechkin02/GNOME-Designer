using System.ComponentModel;
using System.Globalization;
using System.Drawing.Design;
using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

/// <summary>Adapts runtime GTK metadata to the standard WinForms property grid.</summary>
internal sealed class PropertyModel : CustomTypeDescriptor
{
    private readonly List<PropertyDescriptor> entries = [];
    public void Add(string name, string category, string description, Func<string> get, Action<string>? set = null, string[]? choices = null, string? defaultValue = null)
        => entries.Add(new Entry(name, category, description, get, set, choices ?? [], defaultValue));
    public override PropertyDescriptorCollection GetProperties() => new(entries.ToArray(), true);
    public override PropertyDescriptorCollection GetProperties(Attribute[]? attributes) => GetProperties();
    public override object GetPropertyOwner(PropertyDescriptor? pd) => this;

    private sealed class Entry : PropertyDescriptor
    {
        private readonly Func<string> get;
        private readonly Action<string>? set;
        private readonly string[] choices;
        private readonly string? defaultValue;
        public Entry(string name, string category, string description, Func<string> get, Action<string>? set, string[] choices, string? defaultValue)
            : base(name, [new CategoryAttribute(category), new DescriptionAttribute(description)])
        {
            this.get = get;
            this.set = set;
            this.choices = choices;
            this.defaultValue = defaultValue;
        }
        public override Type ComponentType => typeof(PropertyModel);
        public override Type PropertyType => typeof(string);
        public override bool IsReadOnly => set == null;
        public override TypeConverter Converter => choices.Length > 0 ? new ChoiceConverter(choices) : base.Converter;
        public override object? GetEditor(Type editorBaseType)
        {
            if (editorBaseType == typeof(UITypeEditor) && !IsReadOnly)
            {
                if (Name == "font-family") return new VisualValueEditor(true);
                if (Name.EndsWith("color", StringComparison.Ordinal) || Name is "fill" or "stroke" || Category == "Token" && Name == "Value" && get().StartsWith('#')) return new VisualValueEditor(false);
            }
            return base.GetEditor(editorBaseType);
        }
        public override object GetValue(object? component) => get();
        public override void SetValue(object? component, object? value)
        {
            set?.Invoke(Convert.ToString(value, CultureInfo.InvariantCulture) ?? "");
            OnValueChanged(component, EventArgs.Empty);
        }
        public override bool CanResetValue(object component) => set != null && defaultValue != null && get() != defaultValue;
        public override void ResetValue(object component) => SetValue(component, defaultValue);
        public override bool ShouldSerializeValue(object component) => defaultValue == null || get() != defaultValue;
    }

    private sealed class ChoiceConverter(string[] values) : StringConverter
    {
        public override bool GetStandardValuesSupported(ITypeDescriptorContext? context) => true;
        public override bool GetStandardValuesExclusive(ITypeDescriptorContext? context) => false;
        public override StandardValuesCollection GetStandardValues(ITypeDescriptorContext? context) => new(values);
    }
}
