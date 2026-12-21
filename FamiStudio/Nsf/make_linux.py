#!/usr/bin/env python3
# Linux replacement for the "CompileNsfPermutation" part of make.bat (ca65/ld65 from the system, no Windows tools).
#
#   make_linux.py --verify [filter]   Rebuild the existing drivers listed in make.bat and compare with the checked-in
#                                     .bin / .tbl files. Nothing is written to the source tree.
#   make_linux.py --f4a [filter]      Build the F4A variants (-D FAMISTUDIO_EXP_F4A=1) of the multi-expansion drivers.
#                                     Output files are named like the original with "_multi" -> "_multi_f4a"
#                                     and are written in this folder.
#
# "filter" is an optional substring of the driver name.

import os, re, subprocess, sys, tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
LINE = re.compile(r'CALL :CompileNsfPermutation nsf\.cfg, "\{CODEBANKS\}=(\d+)", "([^"]*)", (\S+)')


def parse_make_bat():
    out = []
    with open(os.path.join(HERE, 'make.bat'), encoding='utf-8', errors='replace') as f:
        for line in f:
            m = LINE.search(line)
            if m:
                out.append((int(m.group(1)), m.group(2).split(), m.group(3)))
    return out


def extract_note_table(dbg_path, banks):
    base = 0x10000 - banks * 4096
    lines = []
    for line in open(dbg_path, encoding='utf-8'):
        if (('_note_table_' in line or '_FT2NoteTable' in line) and '_slide_' not in line and '_exp_' not in line
                and 'addrsize=absolute' in line and 'type=lab' in line):
            name = re.search(r'name="([^"]*)"', line).group(1)
            val = int(re.search(r'val=0x([0-9A-Fa-f]+)', line).group(1), 16) - base
            if name and val >= 0:
                lines.append('%s=%d' % (name, val))
    return '\n'.join(lines) + '\n' if lines else ''


def build(banks, defs, name, workdir):
    cfg = open(os.path.join(HERE, 'nsf.cfg')).read().replace('{CODEBANKS}', str(banks))
    cfgp = os.path.join(workdir, 'tmp.cfg')
    open(cfgp, 'w').write(cfg)
    o = os.path.join(workdir, name + '.o')
    b = os.path.join(workdir, name + '.bin')
    d = os.path.join(workdir, name + '.dbg')
    r = subprocess.run(['ca65', 'nsf.s', '-g', '-o', o] + list(defs), cwd=HERE, capture_output=True, text=True)
    if r.returncode:
        return None, r.stderr
    r = subprocess.run(['ld65', '-C', cfgp, '-o', b, o, '--dbgfile', d], cwd=HERE, capture_output=True, text=True)
    if r.returncode:
        return None, r.stderr
    return (b, d), ''


def used_banks(bin_path):
    data = open(bin_path, 'rb').read()[128:]
    n = len(data)
    while n > 0 and data[n - 1] == 0:
        n -= 1
    n += 6  # vectors
    return (n + 4095) // 4096, len(data) // 4096, n


def main():
    args = sys.argv[1:]
    if not args or args[0] not in ('--verify', '--f4a'):
        print(__doc__)
        return 2
    mode = args[0]
    flt = args[1] if len(args) > 1 else ''
    bad = 0
    count = 0
    for banks, defs, name in parse_make_bat():
        if flt not in name:
            continue
        if mode == '--f4a':
            if 'FAMISTUDIO_MULTI_EXPANSION=1' not in defs:
                continue
            defs = defs + ['-D', 'FAMISTUDIO_EXP_F4A=1']
            name = name.replace('_multi_', '_multi_f4a_', 1)
        with tempfile.TemporaryDirectory() as w:
            if mode == '--verify':
                res, err = build(banks, defs, name, w)
                if not res:
                    print('FAIL build', name, err.strip()[:200]); bad += 1; continue
                ref = os.path.join(HERE, name + '.bin')
                same = os.path.exists(ref) and open(ref, 'rb').read() == open(res[0], 'rb').read()
                tref = os.path.join(HERE, name + '.tbl')
                tsame = os.path.exists(tref) and open(tref).read().replace('\r\n', '\n') == extract_note_table(res[1], banks).replace('\r\n', '\n')
                if not (same and tsame):
                    print('DIFF', name, 'bin' if not same else '', 'tbl' if not tsame else ''); bad += 1
                count += 1
            else:
                for b in range(banks, 5):
                    res, err = build(b, defs, name, w)
                    if res:
                        u, padded, n = used_banks(res[0])
                        if u == padded:
                            break
                        # Too many banks for the code, try fewer (only happens if we started too high).
                    res = None
                if not res:
                    print('FAIL build', name, err.strip()[:200]); bad += 1; continue
                import shutil
                shutil.copy(res[0], os.path.join(HERE, name + '.bin'))
                open(os.path.join(HERE, name + '.tbl'), 'w').write(extract_note_table(res[1], padded))
                print('%-70s %d banks, %d bytes used (margin %d)' % (name, padded, n, padded * 4096 - n))
                count += 1
    print('%d driver(s) processed, %d problem(s)' % (count, bad))
    return 1 if bad else 0


if __name__ == '__main__':
    sys.exit(main())
