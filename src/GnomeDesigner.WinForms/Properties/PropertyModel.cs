using System.ComponentModel;
using System.Drawing.Design;
using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

/// <summary>Adapts runtime GTK metadata to the standard WinForms property grid.</summary>
internal sealed class PropertyModel : CustomTypeDescriptor
{
    private readonly List<PropertyDescriptor> entries = [];

    public void Add(string name, string category, string description, Func<string> get, Action<string>? set = null, string[]? choices = null, string? defaultValue = null, WidgetProperty? native = null, UITypeEditor? editor = null)
        => entries.Add(new Entry(name, category, description, get, set, choices ?? [], defaultValue, native, editor));

    public override PropertyDescriptorCollection GetProperties() => new(entries.ToArray(), true);
    public override PropertyDescriptorCollection GetProperties(Attribute[]? attributes) => GetProperties();
    public override object GetPropertyOwner(PropertyDescriptor? pd) => this;

    private sealed class Entry : PropertyDescriptor
    {
        private readonly Func<string> get;
        private readonly Action<string>? set;
        private readonly string[] choices;
        private readonly string? defaultValue;
        private readonly WidgetProperty? native;
        private readonly UITypeEditor? editor;
        private readonly Type propertyType;

        public Entry(string name, string category, string description, Func<string> get, Action<string>? set, string[] choices, string? defaultValue, WidgetProperty? native, UITypeEditor? editor)
            : base(name, [new CategoryAttribute(category), new DescriptionAttribute(description)])
        {
            this.get = get;
            this.set = set;
            this.choices = choices;
            this.defaultValue = defaultValue;
            this.native = native;
            this.editor = editor;
            // Unknown, bound, or out-of-representation source values remain strings. Never coerce them to zero/false.
            var value = get();
            propertyType = native?.Type == "gboolean" && VisualPropertyValue.TryBoolean(value, out _) ? typeof(bool) :
                native != null && (VisualPropertyValue.IsInteger(native.Type) || VisualPropertyValue.IsFloating(native.Type)) && VisualPropertyValue.TryNumber(value, out _) ? typeof(decimal) : typeof(string);
        }

        public override Type ComponentType => typeof(PropertyModel);
        public override Type PropertyType => propertyType;
        public override bool IsReadOnly => set == null;
        public override TypeConverter Converter => propertyType == typeof(string) && choices.Length > 0 && native?.IsFlags != true ? new ChoiceConverter(choices) : base.Converter;

        public override object? GetEditor(Type editorBaseType)
        {
            if (editorBaseType == typeof(UITypeEditor) && !IsReadOnly)
            {
                if (editor != null) return editor;
                if (native?.IsFlags == true && choices.Length > 0) return new FlagValueEditor(choices);
                if (propertyType == typeof(bool)) return new BooleanValueEditor();
                if (propertyType == typeof(decimal) && native != null) return new NumericValueEditor(native);
                if (Name == "font-family") return new VisualValueEditor(true);
                if (Name.EndsWith("color", StringComparison.Ordinal) || Name is "fill" or "stroke" || Category == "Token" && Name == "Value" && get().StartsWith('#')) return new VisualValueEditor(false);
            }
            return base.GetEditor(editorBaseType);
        }

        public override object GetValue(object? component) => propertyType == typeof(bool) && VisualPropertyValue.TryBoolean(get(), out var flag) ? flag : propertyType == typeof(decimal) && VisualPropertyValue.TryNumber(get(), out var number) ? number : get();

        public override void SetValue(object? component, object? value)
        {
            var text = VisualPropertyValue.Format(value);
            if (native != null) VisualPropertyValue.Validate(native, text);
            if (text == get() || propertyType == typeof(bool) && Equals(GetValue(component), value) || propertyType == typeof(decimal) && Equals(GetValue(component), value)) return;
            set?.Invoke(text);
            OnValueChanged(component, EventArgs.Empty);
        }

        public override bool CanResetValue(object component) => set != null && defaultValue != null && get() != defaultValue;
        public override void ResetValue(object component)
        {
            if (set == null || defaultValue == null) return;
            if (native != null) VisualPropertyValue.Validate(native, defaultValue);
            set(defaultValue);
            OnValueChanged(component, EventArgs.Empty);
        }
        public override bool ShouldSerializeValue(object component) => defaultValue == null || get() != defaultValue;
    }

    private sealed class ChoiceConverter(string[] values) : StringConverter
    {
        public override bool GetStandardValuesSupported(ITypeDescriptorContext? context) => true;
        public override bool GetStandardValuesExclusive(ITypeDescriptorContext? context) => false;
        public override StandardValuesCollection GetStandardValues(ITypeDescriptorContext? context) => new(values);
    }
}
