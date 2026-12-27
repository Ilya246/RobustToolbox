// Mono Start
namespace Lidgren.Network;

public static partial class NetUtility
{
    public static bool FitsUnreliableWindow(int bytes, int mtu)
    {
        if (bytes <= mtu - NetConstants.UnfragmentedMessageHeaderSize)
            return true;

        const int maxOverhead = NetConstants.HeaderByteSize + 4 * 5 + 2;
        var window = GetWindowSize(NetDeliveryMethod.Unreliable);
        if (mtu <= maxOverhead || bytes > mtu * window)
            return false;
        if (bytes <= (mtu - maxOverhead) * window)
            return true;

        var chunkSize = NetFragmentationHelper.GetBestChunkSize(NetConstants.MaxFragmentationGroups - 1, bytes, mtu);
        return bytes <= chunkSize * window;
    }
}
// Mono End
