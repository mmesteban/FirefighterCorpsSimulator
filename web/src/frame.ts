import type { Frame, FrameDelta } from "./api";

/** Client-side copy of every cell's fire state, heat and fuel moisture, kept current by applying deltas. */
export class FireFrame {
  readonly states: Uint8Array;
  readonly heat: Float32Array;
  readonly moisture: Float32Array;
  tick = 0;

  constructor(readonly size: number) {
    this.states = new Uint8Array(size);
    this.heat = new Float32Array(size);
    this.moisture = new Float32Array(size);
  }

  static fromSnapshot(frame: Frame, tick: number): FireFrame {
    const f = new FireFrame(frame.states.length);
    f.states.set(frame.states);
    f.heat.set(frame.heat);
    f.moisture.set(frame.moisture);
    f.tick = tick;
    return f;
  }

  /**
   * Applies a delta. Returns false (and changes nothing) if it does not follow on from this frame,
   * in which case the caller should resynchronise from a full snapshot.
   */
  apply(delta: FrameDelta): boolean {
    if (delta.fromTick !== this.tick) return false;
    for (let k = 0; k < delta.indices.length; k++) {
      const i = delta.indices[k];
      this.states[i] = delta.states[k];
      this.heat[i] = delta.heat[k];
      this.moisture[i] = delta.moisture[k];
    }
    this.tick = delta.tick;
    return true;
  }
}
