"""Rendered QA through existing authority entry points; placement is an explicit test fixture."""
import argparse
import csv
import json
import math
from pathlib import Path
import subprocess
import time

import cv2
import numpy as np

parser = argparse.ArgumentParser()
parser.add_argument('--player', required=True)
parser.add_argument('--results', required=True)
args = parser.parse_args()
root = Path(args.results).resolve()
root.mkdir(parents=True, exist_ok=False)
workers, sequences, checks = {}, {}, []


def state(role):
    path = root / f'{role}-state.jsonl'
    if not path.exists():
        return {}
    with path.open('rb') as stream:
        stream.seek(max(0, path.stat().st_size - 14000))
        for line in reversed(stream.read().decode('utf-8', errors='replace').splitlines()):
            try:
                return json.loads(line)
            except ValueError:
                pass
    return {}


def actor(role, slot):
    return next((a for a in state(role).get('actors', []) if a['slot'] == slot), {})


def wait(label, condition, timeout=20):
    deadline = time.monotonic() + timeout
    while time.monotonic() < deadline:
        for role, process in workers.items():
            if process.poll() is not None:
                raise RuntimeError(f'{role} exited {process.returncode}: {label}')
            if state(role).get('fault'):
                raise RuntimeError(state(role)['fault'])
        if condition():
            return
        time.sleep(.04)
    raise TimeoutError(f'{label}: ' + str({r: state(r) for r in workers}))


def command(role, action, **values):
    number = sequences[role] = sequences.get(role, 0) + 1
    path = root / f'{role}-command-{number}.json'
    temporary = path.with_suffix('.tmp')
    temporary.write_text(json.dumps(dict(sequence=number, action=action, **values)), encoding='utf-8')
    temporary.replace(path)
    if role in workers and action != 'quit':
        wait(f'{role} {action}', lambda: state(role).get('command', 0) >= number)


def mark(label):
    print(label, flush=True)
    checks.append(label)
    for role in workers:
        command(role, 'record', label=label)


def launch(role):
    workers[role] = subprocess.Popen([str(Path(args.player).resolve()), '-screen-fullscreen', '0',
        '-screen-width', '960', '-screen-height', '640', '--expressive-qa', role,
        '--expressive-results', str(root), '-logFile', str(root / f'{role}.log')])


def cooldown(role, slot):
    wait('cooldown', lambda: actor(role, slot).get('cooldown', 1) <= 0)


def arrange(distance=1.2):
    command('host', 'arrange', distance=distance)
    wait('placement replicated', lambda: abs(actor('join', 1).get('position', {}).get('x', 0)
        - actor('join', 0).get('position', {}).get('x', 0) - distance) < .12)
    for role in workers:
        command(role, 'camera')


def pickup(kind, owner='host', slot=0, identity=None):
    if identity is None:
        identity = next(i['id'] for i in state('host')['items'] if i['kind'] == kind and not i['flying'])
    command('host', 'atPickup', slot=slot, item=identity)
    time.sleep(.35)
    command(owner, 'pickup', item=identity)
    wait('pickup identity', lambda: actor(owner, slot).get('kind') == {0: 1, 1: 2, 3: 3}[kind])


def throw_recover(kind, role='host', slot=0, recover_role='host', recover_slot=0):
    cooldown(role, slot)
    command(role, 'face', x=0, z=1)
    before = {i['id'] for i in state('host')['items']}
    command(role, 'throw')
    wait('drop settled', lambda: any(i['id'] not in before and i['kind'] == kind and i['dropped'] and not i['flying'] for i in state('host')['items']))
    drop = next(i for i in state('host')['items'] if i['id'] not in before and i['kind'] == kind and i['dropped'] and not i['flying'])
    pickup(kind, recover_role, recover_slot, drop['id'])
    return drop


def close_players():
    for role in list(workers):
        if workers[role].poll() is None:
            command(role, 'quit')
            workers[role].wait(timeout=15)
    workers.clear()


try:
    launch('host')
    wait('host lobby', lambda: state('host').get('members') == 1)
    launch('join')
    wait('two clients', lambda: all(state(r).get('members') == 2 for r in workers))
    for role in workers:
        command(role, 'ready')
    time.sleep(.4)
    command('host', 'start')
    wait('playing', lambda: all(state(r).get('phase') == 'InProgress' for r in workers))
    wait('three weapon kinds', lambda: {i['kind'] for i in state('host').get('items', [])} >= {0, 1, 3})
    mark('Slipper slap and hurt at 60 FPS')
    pickup(0)
    for expected in (8, 6, 4, 2, 0):
        cooldown('host', 0)
        arrange()
        command('host', 'shoot', x=1, z=0)
        wait('slipper damage', lambda expected=expected: actor('host', 1).get('hp') == expected)
        time.sleep(.25)
    mark('X eyes and tongue then angel respawn and protection')
    life = actor('host', 1)['life']
    wait('respawn', lambda: actor('host', 1).get('life', 0) > life)
    wait('protection active on both', lambda: all(actor(r, 1).get('protection', 0) > .2 for r in workers))
    arrange()
    assert actor('host', 1)['protection'] > .15
    command('host', 'shoot', x=1, z=0)
    time.sleep(.12)
    assert actor('host', 1)['hp'] == 10
    wait('protection expired', lambda: actor('host', 1).get('protection', 1) <= 0)
    mark('Slipper throw and retained durability recovery')
    drop = throw_recover(0)
    assert drop['durability'] == 6
    cooldown('host', 0)
    command('host', 'face', x=0, z=1)
    command('host', 'throw')
    wait('empty hands', lambda: actor('host', 0).get('kind') == 0)
    mark('Broom broad sweep and throw')
    pickup(3)
    cooldown('host', 0)
    arrange(2.1)
    command('host', 'shoot', x=1, z=0)
    wait('broom hurt', lambda: actor('host', 1).get('hp') == 8)
    drop = throw_recover(3)
    assert drop['durability'] == 11
    cooldown('host', 0)
    command('host', 'face', x=0, z=1)
    command('host', 'throw')
    wait('empty hands', lambda: actor('host', 0).get('kind') == 0)
    mark('Fish mouth shot and backward recoil')
    pickup(1)
    cooldown('host', 0)
    arrange(4)
    command('host', 'shoot', x=1, z=0)
    wait('fish hurt', lambda: actor('host', 1).get('hp') == 7)
    time.sleep(.5)
    mark('Remote owner recovers fish and shoots back')
    drop = throw_recover(1, recover_role='join', recover_slot=1)
    assert drop['ammo'] == 11
    cooldown('join', 1)
    arrange(4)
    command('join', 'shoot', x=-1, z=0)
    wait('remote shot hit', lambda: actor('host', 0).get('hp') == 9)
    mark('High frame rate movement and fish firing')
    for role in workers:
        command(role, 'fps', fps=240)
    command('host', 'move', x=0, z=.6, seconds=1.1)
    command('join', 'move', x=0, z=.6, seconds=1.1)
    time.sleep(1.5)
    cooldown('join', 1)
    arrange(4)
    command('join', 'shoot', x=-1, z=0)
    wait('high rate shot', lambda: actor('host', 0).get('hp') == 8)
    time.sleep(1)
    close_players()

    command('offline', 'record', label='Offline angel entrance')
    launch('offline')
    wait('offline actors', lambda: len(state('offline').get('actors', [])) == 2)
    time.sleep(1.1)
    mark('Offline slipper hit and flinch')
    command('offline', 'offlinePickup', kind=0)
    command('offline', 'offlineArrange', distance=1.2)
    command('offline', 'camera')
    command('offline', 'offlineShoot', x=0, z=1)
    wait('offline slipper hit', lambda: actor('offline', 1).get('hp') == 8)
    time.sleep(.5)
    command('offline', 'offlineThrow', x=0, z=-1)
    wait('offline unarmed', lambda: actor('offline', 0).get('kind') == 0)
    mark('Offline broom sweep and throw')
    command('offline', 'offlinePickup', kind=3)
    cooldown('offline', 0)
    command('offline', 'offlineArrange', distance=2.1)
    command('offline', 'camera')
    command('offline', 'offlineShoot', x=0, z=1)
    wait('offline broom hit', lambda: actor('offline', 1).get('hp') == 6)
    time.sleep(1)
    command('offline', 'offlineThrow', x=0, z=-1)
    wait('offline unarmed', lambda: actor('offline', 0).get('kind') == 0)
    mark('Offline fish firing recoil and high FPS walk')
    command('offline', 'offlinePickup', kind=1)
    command('offline', 'fps', fps=240)
    cooldown('offline', 0)
    command('offline', 'offlineMove', x=1)
    time.sleep(.8)
    command('offline', 'offlineMove', x=0, z=0)
    command('offline', 'offlineArrange', distance=4)
    command('offline', 'camera')
    for hp in (5, 4, 3, 2, 1, 0):
        cooldown('offline', 0)
        command('offline', 'offlineArrange', distance=4)
        command('offline', 'offlineShoot', x=0, z=1)
        wait('offline projectile damage', lambda hp=hp: actor('offline', 1).get('hp') == hp)
    mark('Offline death expression and Replay restoration')
    time.sleep(1)
    command('offline', 'replay')
    wait('replay restored health', lambda: actor('offline', 1).get('hp') == 10)
    time.sleep(1.4)
    close_players()
    (root / 'result.json').write_text(json.dumps(dict(result='PASSED', checks=checks), indent=2))
finally:
    for process in workers.values():
        if process.poll() is None:
            process.terminate()

for role in ('host', 'join', 'offline'):
    stamps = list(csv.reader((root / f'{role}-capture.csv').open()))
    times = [float(row[1]) for row in stamps]
    width,height=map(int,(root/f'{role}-size.txt').read_text().split(','))
    def read_frame(name):
        raw=np.fromfile(root/name,dtype=np.uint8).reshape(height,width,3)
        return cv2.cvtColor(cv2.flip(raw,0),cv2.COLOR_RGB2BGR)
    path = root / f'expressive-{role}.mp4'
    writer = cv2.VideoWriter(str(path), cv2.CAP_MSMF, cv2.VideoWriter_fourcc(*'H264'), 15, (width, height))
    assert writer.isOpened()
    index = 0
    for tick in range(math.ceil((times[-1] - times[0]) * 15) + 1):
        now = times[0] + tick / 15
        while index + 1 < len(times) and times[index + 1] <= now:
            index += 1
        picture = read_frame(stamps[index][0])
        writer.write(picture)
    writer.release()
    print(f'VIDEO: {path}', flush=True)
