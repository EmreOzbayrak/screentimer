using System;
using System.Runtime.Serialization;

namespace ScreenTime
{
    [DataContract]
    public sealed class TrackingEvent
    {
        [DataMember]
        public DateTime At;

        [DataMember]
        public string Reason;

        [DataMember]
        public double Seconds;
    }
}
