namespace DeveloperAcademy
{
    // A decision with memory; no DPB dependency, so the actual rule can be unit-tested.
    internal sealed class NearbyAlertRule
    {
        private bool _wasAbove;
        private uint? _areaHash;
        private string _areaId = "";

        public void EnterArea(uint hash, string id)
        {
            if (_areaHash == hash && _areaId == id) return;
            _areaHash = hash;
            _areaId = id;
            _wasAbove = false; // Counts in another area must not suppress this area's alert.
        }

        public bool ShouldNotify(int count, int threshold)
        {
            var isAbove = count >= threshold;
            var notify = isAbove && !_wasAbove;
            _wasAbove = isAbove;
            return notify;
        }

        public void Reset() { _wasAbove = false; _areaHash = null; _areaId = ""; }
    }
}
