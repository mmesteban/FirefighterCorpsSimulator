// Typed client for FireSim.Api. Shapes mirror FireSim.Api/Contracts/Dtos.cs.
// Per-cell arrays are flat and row-major (index = y * width + x); cell (0, 0) is the north-west corner.

export type TerrainSource = "Copernicus" | "Synthetic";

export interface GeoPoint {
  latitude: number;
  longitude: number;
}

export interface CellRef {
  x: number;
  y: number;
}

export interface GridBounds {
  center: GeoPoint;
  northWest: GeoPoint;
  northEast: GeoPoint;
  southEast: GeoPoint;
  southWest: GeoPoint;
}

export interface Resolution {
  cellSizeMeters: number;
  elevationMeters: number;
  landCoverMeters: number;
  landCoverSamplesPerAxis: number;
  cellsFinerThanElevation: boolean;
  cellsFinerThanLandCover: boolean;
}

export interface Grid {
  id: string;
  source: TerrainSource;
  width: number;
  height: number;
  cellSizeMeters: number;
  bounds: GridBounds;
  resolution: Resolution;
  minHeight: number;
  maxHeight: number;
  fuelLegend: string[];
  fuel: number[];
  heights: number[];
  attribution: string[];
}

export interface Fuel {
  id: string;
  displayName: string;
  color: string;
  /** Console character for this fuel (ASCII mode). */
  symbol: string;
  burnable: boolean;
  fuelLoad: number;
  ignitionThreshold: number | null;
  moistureOfExtinction: number;
}

export interface Weather {
  windFromDegrees: number;
  windSpeedKmh: number;
  temperatureCelsius: number;
  humidityPercent: number;
}

export interface Stats {
  unburned: number;
  heating: number;
  burning: number;
  cooling: number;
  burned: number;
  burnedAreaHectares: number;
}

export interface Frame {
  states: number[];
  heat: number[];
  /** Fuel moisture, normalised 0–1 (FMC / 35 %). */
  moisture: number[];
}

export interface SimulationSnapshot {
  id: string;
  gridId: string;
  width: number;
  height: number;
  cellSizeMeters: number;
  tick: number;
  elapsedSeconds: number;
  weather: Weather;
  stats: Stats;
  fireStates: string[];
  frame: Frame;
}

export interface FrameDelta {
  simulationId: string;
  fromTick: number;
  tick: number;
  elapsedSeconds: number;
  stats: Stats;
  fireActive: boolean;
  indices: number[];
  states: number[];
  heat: number[];
  moisture: number[];
  ignored?: CellRef[] | null;
}

/** Matches FireSim.Core.Enums.FireState. */
export const FireState = {
  Unburned: 0,
  Heating: 1,
  Burning: 2,
  Burned: 3,
  Cooling: 4,
} as const;

export class ApiError extends Error {
  constructor(public status: number, message: string) {
    super(message);
  }
}

async function request<T>(method: string, path: string, body?: unknown, signal?: AbortSignal): Promise<T> {
  const response = await fetch(path, {
    method,
    headers: body === undefined ? undefined : { "Content-Type": "application/json" },
    body: body === undefined ? undefined : JSON.stringify(body),
    signal,
  });
  if (!response.ok) throw new ApiError(response.status, await describeError(response));
  if (response.status === 204) return undefined as T;
  return (await response.json()) as T;
}

/** Turns ASP.NET problem details into one readable line. */
async function describeError(response: Response): Promise<string> {
  try {
    const problem = await response.json();
    if (problem.errors) return Object.values(problem.errors as Record<string, string[]>).flat().join(" ");
    return problem.detail ?? problem.title ?? `HTTP ${response.status}`;
  } catch {
    return `HTTP ${response.status}`;
  }
}

export const api = {
  fuels: () => request<Fuel[]>("GET", "/api/fuels"),

  createGrid: (
    params: { latitude: number; longitude: number; width: number; height: number; cellSizeMeters: number; source: TerrainSource },
    signal?: AbortSignal,
  ) => request<Grid>("POST", "/api/grids", params, signal),

  createSimulation: (gridId: string, weather: Weather, ignitions: CellRef[]) =>
    request<SimulationSnapshot>("POST", "/api/simulations", { gridId, weather, ignitions }),

  getSimulation: (id: string) => request<SimulationSnapshot>("GET", `/api/simulations/${id}`),

  step: (id: string, ticks: number) => request<FrameDelta>("POST", `/api/simulations/${id}/step`, { ticks }),

  ignite: (id: string, cells: CellRef[]) => request<FrameDelta>("POST", `/api/simulations/${id}/ignitions`, { cells }),

  deleteSimulation: (id: string) => request<void>("DELETE", `/api/simulations/${id}`),
};
