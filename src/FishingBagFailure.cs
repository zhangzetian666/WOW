using System;
namespace WoWProbe
{
    // ERR_INV_FULL events, not empty-slot counts, authorize inventory-full handling.
    public sealed class FishingBagFailure
    {
        bool baseline;uint previous;public bool Pending{get;private set;}
        public bool Observe(OperationObservation o)
        {
            if(o==null||!o.Fresh||o.Farm==null||!o.Farm.Fresh||!o.Farm.KnownCore||!o.BagEventsKnown)return false;
            uint current=o.BagFullEvents;
            if(!baseline){baseline=true;previous=current;return false;}
            uint delta=unchecked(current-previous);previous=current;
            if(delta==0||delta>=0x80000000u)return false; // unchanged or plugin counter reset
            Pending=true;return true;
        }
        public void Handled(){Pending=false;}
    }
}
