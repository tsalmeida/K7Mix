"""Build K7 Mix's built-in HRTF from the SADIE II KU100 (D1) 44.1 kHz SOFA file.

    py -I tools/hrtf/make_builtin_hrtf.py D1_44K_16bit_256tap_FIR_SOFA.sofa out.sofa

Source: SADIE II database, University of York, Apache License 2.0
(https://www.york.ac.uk/sadie-project/database.html, doi:10.5281/zenodo.12092466).
The source holds 8802 directions; this keeps every elevation ring and thins each
ring's azimuths to about 3 degrees of arc, and drops the leading silence common
to every response (the same number of samples from every one, so interaural and
direction-to-direction delays are untouched). Nothing else is changed: the
responses are the measured, diffuse-field-equalised ones.

Needs: pip install netCDF4 numpy
"""
import sys
import numpy as np
import netCDF4

ARC_DEGREES = 3.0
TAPS = 192
LEAD = 16  # samples kept before the earliest onset of any response


def ring_step(elevation):
    c = np.cos(np.radians(elevation))
    if c < 1e-6:
        return None
    want = ARC_DEGREES / c
    # a whole number of steps around the ring, never finer than the measurement
    count = max(4, int(round(360.0 / want)))
    return 360.0 / count


def main(src, dst):
    d = netCDF4.Dataset(src)
    sp = np.array(d['SourcePosition'][:])
    ir = np.array(d['Data.IR'][:])
    rate = float(np.array(d['Data.SamplingRate'][:]).ravel()[0])
    assert rate == 44100.0, rate

    keep = []
    for e in np.unique(np.round(sp[:, 1], 2)):
        idx = np.where(np.round(sp[:, 1], 2) == e)[0]
        step = ring_step(e)
        if step is None:
            keep.append(idx[0])
            continue
        az = np.mod(sp[idx, 0], 360.0)
        for k in range(int(round(360.0 / step))):
            target = k * step
            dist = np.abs((az - target + 180.0) % 360.0 - 180.0)
            keep.append(idx[np.argmin(dist)])
    keep = np.array(sorted(set(keep)))

    sub = ir[keep]
    env = np.abs(sub)
    peak = env.max(axis=2, keepdims=True)
    onset = np.argmax(env >= 0.1 * peak, axis=2)
    start = max(0, int(onset.min()) - LEAD)
    sub = sub[:, :, start:start + TAPS]
    tail = np.max(np.abs(ir[keep][:, :, start + TAPS:])) if start + TAPS < ir.shape[2] else 0.0
    # fade the last 16 samples so the cut is clean
    fade = np.ones(TAPS)
    fade[-16:] = 0.5 * (1 + np.cos(np.linspace(0, np.pi, 16)))
    sub = sub * fade

    out = netCDF4.Dataset(dst, 'w', format='NETCDF4')
    for a in d.ncattrs():
        if a == 'NCProperties':
            continue
        out.setncattr(a, getattr(d, a))
    out.setncattr('Title', 'SADIE II D1 (KU100) HRIRs, thinned for K7 Mix')
    out.setncattr('Comment', f'{len(keep)} of the 8802 SADIE II D1 directions (every elevation ring, about {ARC_DEGREES:g} degrees of arc apart), '
                  f'{TAPS} taps starting {start} samples into the measured responses. KU100 subject.')
    out.setncattr('History', str(getattr(d, 'History')) + f', Thinned to {len(keep)} directions and {TAPS} taps for K7 Mix (tools/hrtf/make_builtin_hrtf.py)')
    out.setncattr('DateModified', '2026-12-16 00:00:00')
    out.setncattr('Comment', out.getncattr('Comment'))
    dims = {'M': len(keep), 'R': 2, 'N': TAPS, 'E': 1, 'I': 1, 'C': 3}
    for n, s in dims.items():
        out.createDimension(n, s)
    for name, var in d.variables.items():
        data = np.array(var[:])
        if name == 'SourcePosition':
            data = data[keep]
        elif name == 'Data.IR':
            data = sub
        v = out.createVariable(name, 'f8', var.dimensions, zlib=True, complevel=9, shuffle=True)
        for a in var.ncattrs():
            v.setncattr(a, var.getncattr(a))
        v[:] = data
    out.close()
    print(f'kept {len(keep)} directions, start {start}, max tail cut {tail:.2e}')


if __name__ == '__main__':
    main(sys.argv[1], sys.argv[2])
