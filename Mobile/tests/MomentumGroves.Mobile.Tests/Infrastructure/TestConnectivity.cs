namespace MomentumGroves.Mobile.Tests.Infrastructure;

public class TestConnectivity : IConnectivity
{
    private NetworkAccess _access = NetworkAccess.None;
    public IEnumerable<ConnectionProfile> ConnectionProfiles => [];
    public event EventHandler<ConnectivityChangedEventArgs>? ConnectivityChanged;

    public NetworkAccess NetworkAccess
    {
        get => _access;
        set
        {
            _access = value;
            ConnectivityChanged?.Invoke(this, new ConnectivityChangedEventArgs(value, ConnectionProfiles));
        }
    }
}
