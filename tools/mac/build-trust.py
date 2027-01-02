#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-2.0-or-later
# From Revod's work on the native Mac client, used and published with Revod's permission.
"""Build forever-trust.dylib (Resources/mac-client/forever-trust.c) for one server's certificates. macOS with the Xcode Command Line Tools."""
import argparse
import hashlib
import shutil
import subprocess
from datetime import datetime, timezone
from pathlib import Path

HERE = Path(__file__).resolve().parent
SOURCE = HERE.parent.parent / 'src/WowForeverLauncher.Core/Resources/mac-client/forever-trust.c'


def build(root, leaf, output_dir):
    output = Path(output_dir).resolve()
    # local-ca.h next to the source would end up inside the launcher, and an old one would be used again
    if output == SOURCE.parent:
        raise SystemExit('Build into another folder, then copy forever-trust.dylib.')
    output.mkdir(parents=True, exist_ok=True)
    parts = []
    for name, path in [('root', root), ('leaf', leaf)]:
        subprocess.run(['openssl', 'x509', '-in', str(path), '-checkend', '0', '-noout'], check=True)
        der = subprocess.check_output(['openssl', 'x509', '-in', str(path), '-outform', 'DER'])
        values = ','.join(f'0x{byte:02x}' for byte in der)
        parts.append(f'static const unsigned char local_{name}_der[] = {{{values}}};\n')
    (output / 'local-ca.h').write_text(''.join(parts))
    end = subprocess.check_output(['openssl', 'x509', '-in', str(leaf), '-noout', '-enddate'], text=True).strip().split('=', 1)[1]
    expires = datetime.strptime(end, '%b %d %H:%M:%S %Y %Z').replace(tzinfo=timezone.utc)

    # a quoted include looks in the folder of the source first: the copy finds the local-ca.h made above
    source = output / SOURCE.name
    shutil.copy2(SOURCE, source)
    dylib = output / 'forever-trust.dylib'
    # the install name: without it the library would carry the full path of this folder
    subprocess.run(['cc', '-dynamiclib', '-arch', 'arm64', '-O2', '-Wall', '-Wextra', '-Werror', '-Wno-deprecated-declarations',
                    '-install_name', '@rpath/forever-trust.dylib', '-framework', 'Security', '-framework', 'CoreFoundation',
                    '-o', str(dylib), str(source)], check=True)
    subprocess.run(['codesign', '--force', '--sign', '-', '--timestamp=none', str(dylib)], check=True)
    subprocess.run(['codesign', '--verify', '--strict', str(dylib)], check=True)
    print(f'Built {dylib}')
    print(f'TrustBridgeSha256  {hashlib.sha256(dylib.read_bytes()).hexdigest()}')
    print(f'TrustLeafNotAfter  {expires.isoformat()}')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--root', default=HERE / 'trust-certs/root-ca.crt', help="the server's certificate authority, PEM (default: the one in the official download)")
    parser.add_argument('--leaf', default=HERE / 'trust-certs/server.crt', help="the server's certificate, PEM (default: the one in the official download)")
    parser.add_argument('--output-dir', required=True)
    arguments = parser.parse_args()
    build(arguments.root, arguments.leaf, arguments.output_dir)
