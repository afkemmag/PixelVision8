import argparse
import json
import re
import shutil
from pathlib import Path
from zipfile import ZipFile


def stamp(tag):
    bios = Path('Content/bios.json')
    project = Path('Runners/Desktop/PixelVision8.DesktopRunner.csproj')
    settings = json.loads(bios.read_text(encoding='utf-8'))
    xml = project.read_text(encoding='utf-8')
    if settings['SystemVersion'] != 'v0.0.0' or xml.count('<Version>0.0.0</Version>') != 1:
        raise ValueError('Missing release version placeholder')
    settings['SystemVersion'] = tag
    bios.write_text(json.dumps(settings, indent=2), encoding='utf-8')
    project.write_text(xml.replace('<Version>0.0.0</Version>', f'<Version>{tag[1:]}</Version>'), encoding='utf-8')


def verify(tag):
    folder = Path('Releases/Final')
    assets = folder / 'assets'
    assets.mkdir(exist_ok=True)
    for platform, runtime, magic in [
        ('macos', 'libcoreclr.dylib', b'\xcf\xfa\xed\xfe'),
        ('win', 'coreclr.dll', b'MZ'),
        ('linux', 'libcoreclr.so', b'\x7fELF'),
    ]:
        source = folder / f'pixel-vision-8-{platform}.zip'
        asset = assets / f'pixel-vision-8-{tag}-{platform}.zip'
        root = 'Pixel Vision 8.app/Contents/MacOS/' if platform == 'macos' else ''
        launcher = root + ('Pixel Vision 8.exe' if platform == 'win' else 'Pixel Vision 8')
        with ZipFile(source) as package:
            # Cross-publishing on Windows can drop the Unix executable bits.
            if platform != 'win' and not (package.getinfo(launcher).external_attr >> 16 & 0o100):
                with ZipFile(asset, 'w') as output:
                    for entry in package.infolist():
                        if entry.filename == launcher:
                            entry.create_system = 3
                            entry.external_attr = 0o100755 << 16
                        output.writestr(entry, package.read(entry))
            else:
                shutil.copyfile(source, asset)
        with ZipFile(asset) as package:
            bad = package.testzip()
            if bad is not None or len(set(package.namelist())) != len(package.infolist()):
                raise ValueError(f'{asset}: corrupt or duplicate entries ({bad})')
            required = [root + name for name in (
                runtime, 'Pixel Vision 8.dll', 'Content/PixelVisionOS/Tools/WorkspaceTool/code.lua',
            )]
            if platform == 'macos':
                required.append('Pixel Vision 8.app/Contents/Info.plist')
            if platform == 'linux':
                required += ['install.sh', 'Icon.png']
            for name in required:
                if not package.getinfo(name).file_size:
                    raise ValueError(f'{asset}: empty {name}')
            with package.open(launcher) as stream:
                if stream.read(len(magic)) != magic:
                    raise ValueError(f'{asset}: wrong launcher format')
            if json.loads(package.read(root + 'Content/bios.json'))['SystemVersion'] != tag:
                raise ValueError(f'{asset}: wrong BIOS version')
            print(f'{asset}: verified {len(package.infolist())} entries')


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('operation', choices=['stamp', 'verify'])
    parser.add_argument('tag')
    args = parser.parse_args()
    if not re.fullmatch(r'v(?:0|[1-9][0-9]*)(?:\.(?:0|[1-9][0-9]*)){2}', args.tag):
        parser.error('Expected vMAJOR.MINOR.PATCH')
    if args.operation == 'stamp':
        stamp(args.tag)
    else:
        verify(args.tag)
