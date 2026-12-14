namespace DynamicIsland.Services;

internal sealed class FullscreenTaskbarState
{
    public bool Parked { get; private set; }
    private bool _opened;
    public bool HasButton => Parked && !_opened;
    public bool SuppressIsland => HasButton;

    public void Update(bool enabled, bool fullscreen, bool own, bool shell)
    {
        if (!enabled || !fullscreen && !own && !shell)
        {
            Parked = _opened = false;
        }
        else if (fullscreen)
        {
            Parked = true;
            _opened = false;
        }
        // Opening Start or clicking our button doesn't terminate the fullscreen session.
    }

    public void Open() => _opened = Parked;
}
