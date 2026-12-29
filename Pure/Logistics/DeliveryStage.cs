namespace Nucleus.Pure.Logistics
{
    /// <summary>Where a delivery by air is, for the debug window.</summary>
    public enum DeliveryStage : byte
    {
        /// <summary>Ordered, the aircraft has not appeared yet.</summary>
        Queued,
        EnRoute,
        /// <summary>Missed its drop zone and flies out for another pass.</summary>
        GoingAround,
        Dropping,
        /// <summary>Landed at the airbase it serves, still rolling.</summary>
        Taxiing,
        Unloading,
        /// <summary>Infantry aboard takes the airbase.</summary>
        Capturing,
        Delivered,
    }

    public struct DeliveryState
    {
        public bool HasAircraft;
        public bool Delivered;
        public bool GoingAround;
        /// <summary>Unloads over the ramp after landing.</summary>
        public bool Lands;
        /// <summary>Mission times; 0 = not yet.</summary>
        public double FirstDropAt;
        public double TaxiSince;
        public double UnloadSince;
        public double CaptureSince;
    }

    public static class DeliveryStages
    {
        public static DeliveryStage Of(in DeliveryState s)
        {
            if (s.Delivered)
            {
                return DeliveryStage.Delivered;
            }
            if (!s.HasAircraft)
            {
                return DeliveryStage.Queued;
            }
            if (s.CaptureSince > 0.0)
            {
                return DeliveryStage.Capturing;
            }
            if (s.Lands)
            {
                return s.TaxiSince <= 0.0 ? DeliveryStage.EnRoute : s.UnloadSince > 0.0 ? DeliveryStage.Unloading : DeliveryStage.Taxiing;
            }
            return s.GoingAround ? DeliveryStage.GoingAround : s.FirstDropAt > 0.0 ? DeliveryStage.Dropping : DeliveryStage.EnRoute;
        }

        public static string Name(DeliveryStage stage)
        {
            switch (stage)
            {
                case DeliveryStage.Queued: return "QUEUED";
                case DeliveryStage.EnRoute: return "EN ROUTE";
                case DeliveryStage.GoingAround: return "GOING AROUND";
                case DeliveryStage.Dropping: return "DROPPING";
                case DeliveryStage.Taxiing: return "TAXIING";
                case DeliveryStage.Unloading: return "UNLOADING";
                case DeliveryStage.Capturing: return "CAPTURING";
                default: return "DELIVERED";
            }
        }
    }
}
