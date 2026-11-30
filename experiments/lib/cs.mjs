// The JS scope as the C# plugin core reads it (ScopeConfig, System.Text.Json: PascalCase, enum by name).
const screws = (s) => s && { Radius: s.radius, Pitch: s.pitch, Angles: s.angles, Labels: s.labels };
const TYPE = { classic: 'Classic', acf: 'Acf', edge: 'Edge' };
export const toCs = (s) => ({
  Key: s.key, Name: s.name, Type: TYPE[s.type], D: s.D, F: s.F, F1: s.f1, B: s.b, SecGap: s.secGap, ObsD: s.obsD, ObsLen: s.obsLen,
  SecD: s.secD, PriD: s.priD, HoleD: s.holeD, BafID: s.bafID, BafOD: s.bafOD, BafZ: s.bafZ, BafZ2: s.bafZ2, PortD: s.portD, PortZ: s.portZ,
  SecPivot: s.secPivot, PriPivot: s.priPivot, CorrT: s.corrT, CorrN: s.corrN, Neutral: s.neutral, FocusPrimary: s.focusPrimary,
  K2: s.K2 ?? null, Lens: s.lens ? { Z: s.lens.z, T1: s.lens.t1, Gap: s.lens.gap, T2: s.lens.t2, N1: s.lens.n1, N2: s.lens.n2, ClearD: s.lens.clearD, Field: s.lens.field } : null,
  Pixel: s.pixel, Bin: s.bin, Nx: s.nx, Ny: s.ny, CamRot: s.camRot, Lambda: s.lambda,
  SecondaryScrews: screws(s.secondaryScrews), TilterScrews: screws(s.tilterScrews),
});
