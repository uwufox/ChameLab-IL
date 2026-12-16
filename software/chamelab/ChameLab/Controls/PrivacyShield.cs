using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.VisualTree;

namespace ChameLab.Controls;

public sealed class PrivacyShield : ContentControl
{
    public static readonly StyledProperty<bool> HideProperty =
        AvaloniaProperty.Register<PrivacyShield, bool>(nameof(Hide));
    public static readonly StyledProperty<object?> RevealScopeProperty =
        AvaloniaProperty.Register<PrivacyShield, object?>(nameof(RevealScope));
    public static readonly StyledProperty<object?> RevealScope2Property =
        AvaloniaProperty.Register<PrivacyShield, object?>(nameof(RevealScope2));

    private ContentPresenter? _presenter;
    private Button? _reveal;
    private bool _revealed;
    private readonly List<Visual> _visibilityAncestors = [];

    public PrivacyShield()
    {
        Template = new FuncControlTemplate<PrivacyShield>((owner, _) =>
        {
            var presenter = new ContentPresenter();
            presenter.Bind(ContentPresenter.ContentProperty, owner.GetObservable(ContentProperty));
            var button = new Button { Content = "********", HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left };
            button.Click += (_, _) => owner.Reveal();
            owner._presenter = presenter;
            owner._reveal = button;
            owner.UpdateVisibility();
            return new Grid { Children = { presenter, button } };
        });
        DataContextChanged += (_, _) => ResetReveal();
        DetachedFromVisualTree += (_, _) => ResetReveal();
    }

    public bool Hide
    {
        get => GetValue(HideProperty);
        set => SetValue(HideProperty, value);
    }

    public object? RevealScope
    {
        get => GetValue(RevealScopeProperty);
        set => SetValue(RevealScopeProperty, value);
    }

    public object? RevealScope2
    {
        get => GetValue(RevealScope2Property);
        set => SetValue(RevealScope2Property, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == HideProperty || change.Property == RevealScopeProperty
            || change.Property == RevealScope2Property || change.Property == IsVisibleProperty && !IsVisible)
            ResetReveal();
    }

    private void Reveal()
    {
        if (_revealed) return;
        _revealed = true;
        foreach (var ancestor in this.GetVisualAncestors())
        {
            ancestor.PropertyChanged += OnAncestorPropertyChanged;
            _visibilityAncestors.Add(ancestor);
        }
        UpdateVisibility();
    }

    private void OnAncestorPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs change)
    {
        if (change.Property == IsVisibleProperty && sender is Visual { IsVisible: false })
            ResetReveal();
    }

    private void ResetReveal()
    {
        _revealed = false;
        foreach (var ancestor in _visibilityAncestors)
            ancestor.PropertyChanged -= OnAncestorPropertyChanged;
        _visibilityAncestors.Clear();
        UpdateVisibility();
    }

    private void UpdateVisibility()
    {
        var masked = Hide && !_revealed;
        if (_presenter is not null) _presenter.IsVisible = !masked;
        if (_reveal is not null) _reveal.IsVisible = masked;
    }
}