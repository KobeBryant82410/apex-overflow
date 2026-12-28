"""Download original Open3Dhk glTF map sheets with resumable byte ranges."""
import argparse
import concurrent.futures
import http.client
import io
import json
import os
import re
import shutil
import tempfile
import time
import urllib.request
import zipfile
from pathlib import Path, PurePosixPath


def sheet_url(sheet):
    if not re.fullmatch(r'[0-9]{1,2}-[NS][EW]-[0-9]{1,2}[ABCD]', sheet):
        raise ValueError(sheet)
    return f'https://download.map.gov.hk/api/3d-zip/GLTF/{sheet}.zip'


def write_atomic(path, data):
    path.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.NamedTemporaryFile(dir=path.parent, delete=False) as stream:
        temp = Path(stream.name)
        stream.write(data)
    try:
        for attempt in range(6):
            try:
                temp.replace(path)
                return
            except PermissionError:
                if attempt == 5:
                    raise
                time.sleep(0.02 * 2**attempt)
    finally:
        temp.unlink(missing_ok=True)


class RemoteSheet:
    """Read ZIP members over HTTP ranges, caching the directory and compressed chunks."""

    def __init__(self, sheet, folder):
        self.url = sheet_url(sheet)
        self.cache = folder / sheet / 'ranges'
        self.cache.mkdir(parents=True, exist_ok=True)
        self.position = 0
        self.start = 0
        self.buffer = b''
        for attempt in range(6):
            try:
                with urllib.request.urlopen(urllib.request.Request(self.url, method='HEAD'), timeout=30) as response:
                    self.size = int(response.getheader('Content-Length'))
                    self.revision = response.getheader('Last-Modified', '')
                break
            except (OSError, http.client.HTTPException):
                if attempt == 5:
                    raise
                time.sleep(2**attempt)
        marker = self.cache / 'source.txt'
        version = self.revision + str(self.size)
        if marker.exists() and marker.read_text() != version:
            raise ValueError(f'{sheet} has changed, use a new cache directory')
        if not marker.exists():
            write_atomic(marker, version.encode())
        blocks = self.cache.parent / 'source.txt'
        self.use_blocks = blocks.exists() and blocks.read_text() == version
        self.tail_start = max(0, self.size - 65536)
        self.tail = self._range(self.tail_start, self.size)

    def seekable(self):
        return True

    def readable(self):
        return True

    def tell(self):
        return self.position

    def seek(self, offset, whence=io.SEEK_SET):
        self.position = (0, self.position, self.size)[whence] + offset
        if self.position < 0:
            raise OSError('Seek before start of archive')
        return self.position

    def _range(self, start, end):
        chunk = 8 * 1024 * 1024
        left = start // chunk * chunk
        pieces = []
        while left < end:
            cached = self.cache.parent / f'{left}.part'
            if not self.use_blocks or not cached.exists() or cached.stat().st_size < min(end-left, chunk):
                break
            with cached.open('rb') as stream:
                stream.seek(max(0, start-left))
                pieces.append(stream.read(min(end, left+chunk)-max(start, left)))
            left += chunk
        else:
            return b''.join(pieces)
        part = self.cache / f'{start}-{end}.part'
        fetch(self.url, part, start, end - 1, self.size, self.revision)
        return part.read_bytes()

    def prefetch(self, members):
        first = min(member.header_offset for member in members)
        last = max(member.header_offset + 30 + len(member.filename.encode()) +
                   len(member.extra) + member.compress_size + 128 for member in members)
        payload = sum(member.compress_size for member in members)
        if last - first <= payload + 131072 and payload <= 96 * 1024 * 1024:
            self.buffer = self._range(first, min(self.size, last))
            self.start = first

    def read(self, count=-1):
        start = self.position
        if start >= self.size or count == 0:
            return b''
        end = self.size if count < 0 else min(self.size, start + count)
        if start >= self.tail_start:
            result = self.tail[start-self.tail_start:end-self.tail_start]
        else:
            if not (self.start <= start and end <= self.start + len(self.buffer)):
                self.start = start
                self.buffer = self._range(start, min(self.size, max(start + 4096, end)))
            result = self.buffer[start-self.start:end-self.start]
        self.position = end
        return result


def terrain(sheet, folder, images=False):
    """Cache CRC-checked, unmodified HK80 terrain files and return the glTF path."""
    folder = Path(folder)
    sheet_url(sheet)
    local = folder / (sheet + '.zip')
    source = local if local.exists() and zipfile.is_zipfile(local) else RemoteSheet(sheet, folder)
    with zipfile.ZipFile(source) as archive:
        models = [name for name in archive.namelist() if name.startswith('TERRAIN') and name.lower().endswith('.gltf')]
        if len(models) != 1:
            raise ValueError(f'{sheet}: expected one terrain model, found {len(models)}')
        entry = PurePosixPath(models[0])
        if entry.is_absolute() or '..' in entry.parts or ':' in str(entry) or chr(92) in str(entry):
            raise ValueError(entry)
        model = folder / sheet / 'terrain' / entry
        data = archive.read(str(entry))
        doc = json.loads(data)
        for item in doc['buffers'] + (doc.get('images', []) if images else []):
            name = item['uri']
            if Path(name).name != name or ':' in name:
                raise ValueError(name)
            raw = archive.read(str(entry.parent / name))
            if 'byteLength' in item and len(raw) != item['byteLength']:
                raise ValueError(f'{sheet}: truncated {name}')
            write_atomic(model.parent / name, raw)
        write_atomic(model, data)
    return model


def lock_segment(stream):
    if os.name == 'nt':
        import msvcrt
        stream.seek(0)
        msvcrt.locking(stream.fileno(), msvcrt.LK_LOCK, 1)
    else:
        import fcntl
        fcntl.flock(stream.fileno(), fcntl.LOCK_EX)


def fetch(url, path, first, last, size, revision=None):
    if not 0 <= first <= last < size:
        raise ValueError(f'Invalid range {first}-{last}/{size}')
    length = last - first + 1
    for attempt in range(8):
        try:
            with path.open('a+b') as target:
                lock_segment(target)
                if target.seek(0, io.SEEK_END) > length:
                    target.truncate(0)
                    target.seek(0)
                while target.tell() < length:
                    offset = first + target.tell()
                    end = min(last, ((offset >> 31) + 1) * 2**31 - 1)
                    request = urllib.request.Request(url, headers={'Range': f'bytes={offset}-{end}'})
                    with urllib.request.urlopen(request, timeout=60) as response:
                        if response.getheader('Content-Range') != f'bytes {offset}-{end}/{size}':
                            raise ValueError('Unexpected byte range')
                        if revision and response.getheader('Last-Modified') != revision:
                            raise ValueError('Sheet changed while fetching data')
                        shutil.copyfileobj(response, target, 65536)
                    if target.tell() != end - first + 1:
                        raise IOError(f'Incomplete segment {path}')
                return
        except (OSError, http.client.HTTPException):
            if attempt == 7:
                raise
            time.sleep(min(20, 2**attempt))


def validate(path):
    with zipfile.ZipFile(path) as archive:
        bad = archive.testzip()
        if bad:
            raise ValueError(f'CRC mismatch in {bad}')
        names = set(archive.namelist())
        models = textures = 0
        for name in names:
            if not name.lower().endswith('.gltf'):
                continue
            doc = json.loads(archive.read(name))
            models += 1
            textures += len(doc.get('images',[]))
            for item in doc.get('images',[])+doc['buffers']:
                if 'uri' not in item or item['uri'].startswith('data:'):
                    continue
                asset = str(PurePosixPath(name).parent/item['uri'])
                if asset not in names:
                    raise ValueError(f'Missing {asset}')
        if not models or not textures:
            raise ValueError('No textured models')
        print(path,models,'models',textures,'textures',flush=True)


def download(sheet, folder):
    url = sheet_url(sheet)
    parts = folder/sheet
    parts.mkdir(exist_ok=True,parents=True)
    target = folder/(sheet+'.zip')
    with urllib.request.urlopen(urllib.request.Request(url,headers={'Range':'bytes=0-0'}),timeout=30) as response:
        size = int(response.getheader('Content-Range').split('/')[-1])
        revision = response.getheader('Last-Modified','')
        version = revision + str(size)
    if target.exists() and target.stat().st_size==size:
        return validate(target)
    prefix = target.stat().st_size if target.exists() else 0
    marker = parts/'source.txt'
    if marker.exists() and marker.read_text()!=version:
        raise ValueError('Sheet changed, use a new cache directory')
    marker.write_text(version)
    chunk = 8*1024*1024
    paths = []
    with concurrent.futures.ThreadPoolExecutor(6) as pool:
        jobs = []
        for start in range(prefix,size,chunk):
            part = parts/f'{start}.part'
            paths.append(part)
            jobs.append(pool.submit(fetch,url,part,start,min(size,start+chunk)-1,size,revision))
        for index,job in enumerate(jobs):
            job.result()
            print(sheet,index+1,'/',len(jobs),flush=True)
    staging = parts/'assembled.zip'
    with staging.open('wb') as output:
        for piece in ([target] if prefix else [])+paths:
            with piece.open('rb') as source:
                shutil.copyfileobj(source,output)
    validate(staging)
    staging.replace(target)
    for part in paths:
        part.unlink()


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('folder',type=Path)
    parser.add_argument('sheets',nargs='+')
    args = parser.parse_args()
    for sheet in args.sheets:
        download(sheet,args.folder)
