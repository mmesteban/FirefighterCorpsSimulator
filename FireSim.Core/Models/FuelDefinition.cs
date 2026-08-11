using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace FireSim.Core.Models
{
    internal class FuelDefinition
    {
        public float IgnitionThreshold { get; set; }
        public float HeatOutputPerTick { get; set; }
        public float FuelConsumptionPerTick { get; set; }
    }
}
