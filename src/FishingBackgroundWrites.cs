using System;
using System.Threading.Tasks;
namespace WoWProbe
{
    // Preserve file ordering without waiting for disk on the Windows message thread.
    public sealed class FishingBackgroundWrites
    {
        readonly object gate=new object();Task tail=Task.FromResult(0);readonly Action<Exception> failed;
        public FishingBackgroundWrites(Action<Exception> failed){this.failed=failed;}
        public void Enqueue(Action action){lock(gate)tail=tail.ContinueWith(t=>{try{action();}catch(Exception e){if(failed!=null)failed(e);}},TaskScheduler.Default);}
        public Task Drain(){lock(gate)return tail;}
    }
}
