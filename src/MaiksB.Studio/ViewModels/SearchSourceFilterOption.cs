using ReactiveUI.Reactive;

namespace MaiksB.Studio.ViewModels;

/// <summary>A presentation-only choice; its identifier is always intersected with live grants before use.</summary>
public sealed class SearchSourceFilterOption : ReactiveObject
{
    private readonly Action _changed;
    private string _label;
    private bool _isSelected;

    internal SearchSourceFilterOption(string sourceId, string label, Action changed)
    {
        SourceId = sourceId;
        _label = label;
        _changed = changed;
    }

    /// <summary>Identifier of the visible source choice, not an authorization token.</summary>
    public string SourceId { get; }

    /// <summary>Safe localized source label.</summary>
    public string Label { get => _label; internal set => this.RaiseAndSetIfChanged(ref _label, value); }

    /// <summary>Whether this source is included when selected-source mode is active.</summary>
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value) return;
            this.RaiseAndSetIfChanged(ref _isSelected, value);
            _changed();
        }
    }

    internal void SetSelectedWithoutNotification(bool value)
    {
        if (_isSelected == value) return;
        this.RaiseAndSetIfChanged(ref _isSelected, value, nameof(IsSelected));
    }
}
