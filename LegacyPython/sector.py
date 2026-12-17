"""Resolve Aurora F; references using ISC INFO search directories."""
from pathlib import Path

def read_sector_text(path):
    raw = path.read_bytes()
    if b'\x00' in raw:
        raise ValueError('Binary file or UTF-16')
    try:
        return raw.decode('utf-8-sig')
    except UnicodeDecodeError:
        return raw.decode('cp1251')

def sector_directories(isc, text):
    isc = Path(isc).resolve()
    root = isc.parent
    directories = []
    section = ''
    for line in text.splitlines():
        line = line.split('//', 1)[0].strip()
        if line.startswith('['):
            section = line.upper()
        elif section == '[INFO]':
            for value in line.split(';'):
                relative = Path(value.strip().replace('\\', '/'))
                if not value.strip() or relative.is_absolute():
                    continue
                for base in (root, root/'Include'):
                    candidate = (base/relative).resolve()
                    if candidate.is_dir() and candidate not in directories:
                        directories.append(candidate)
    return directories

def discover_sector(isc, text):
    isc = Path(isc).resolve()
    root = isc.parent
    bases = [*sector_directories(isc, text), root, root/'Include']
    loaded = {isc: text}
    pending = [isc]
    missing = []
    while pending:
        current = pending.pop()
        for number, line in enumerate(loaded[current].splitlines(), 1):
            line = line.split('//', 1)[0].strip()
            if not line.upper().startswith('F;'):
                continue
            if any(field.strip() for field in line.split(';')[2:]):
                continue  # A taxiway named F is a point, not an Include.
            reference = line.split(';')[1].strip().strip('"').replace('\\', '/')
            if not reference:
                continue
            target = next(((base/reference).resolve() for base in [current.parent, *bases]
                           if (base/reference).is_file()), None)
            if target is None:
                missing.append(f'{current.name}:{number}: {reference}')
            elif target not in loaded:
                try:
                    loaded[target] = read_sector_text(target)
                    pending.append(target)
                except (OSError, ValueError) as error:
                    missing.append(f'{reference}: {error}')
    return loaded, missing
