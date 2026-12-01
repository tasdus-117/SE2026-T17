"""Two rendered Windows processes; fixture placement only, gameplay uses owner Commands."""
import argparse
import json
import pathlib
import subprocess
import time

parser = argparse.ArgumentParser()
parser.add_argument('--player', required=True)
parser.add_argument('--results', required=True)
parser.add_argument('--port', type=int, default=27942)
args = parser.parse_args()
root = pathlib.Path(args.results).resolve()
root.mkdir(parents=True, exist_ok=False)
workers, commands, checks = {}, {}, []

def state(role):
    path = root / f'{role}-frames.jsonl'
    if not path.exists(): return {}
    with path.open('rb') as file:
        file.seek(max(0, path.stat().st_size - 16000))
        lines = file.read().decode('utf-8', errors='replace').splitlines()
    for line in reversed(lines):
        try: return json.loads(line)
        except ValueError: pass
    return {}

def wait(label, predicate, timeout=15):
    deadline = time.monotonic() + timeout
    while time.monotonic() < deadline:
        for role, worker in workers.items():
            if worker.poll() is not None: raise AssertionError(f'{role} exited {worker.returncode}: {label}')
            if state(role).get('fault'): raise AssertionError(state(role)['fault'])
        if predicate():
            checks.append(label)
            print('PASS:', label, flush=True)
            return
        time.sleep(.025)
    raise AssertionError(f'Timed out: {label}; states={state("host")}, {state("join")}')

def launch(role):
    workers[role] = subprocess.Popen([str(pathlib.Path(args.player).resolve()), '-screen-fullscreen', '0',
        '-screen-width', '960', '-screen-height', '640', '--combat-smoke', role, '--combat-port', str(args.port),
        '--combat-results', str(root), '-logFile', str(root / f'{role}.log')])

def send(role, action, **values):
    sequence = commands[role] = commands.get(role, 0) + 1
    (root / f'{role}-command-{sequence}.json').write_text(json.dumps(dict(sequence=sequence, action=action, **values)), encoding='utf-8')

def actor(role, slot): return next((a for a in state(role).get('actors', []) if a['slot'] == slot), {})
def both(slot, key, value): return all(actor(r, slot).get(key) == value for r in workers)
def drop(role='host'): return next((i for i in state(role).get('items', []) if i['dropped']), None)
def capture():
    for role in workers: send(role, 'capture')
def pickup(slot, kind, owner):
    send('host', 'atPickup', slot=slot, kind=kind)
    time.sleep(.3)
    send(owner, 'pickup')

report = dict(topology='1 host + 1 independent join; localhost KCP; rendered 960x640; no injected latency/loss',
              port=args.port, checks=checks, result='FAILED')
try:
    launch('host')
    wait('Host entered MainMenu lobby', lambda: state('host').get('members') == 1)
    launch('join')
    wait('Both clients entered MainMenu lobby', lambda: all(state(r).get('members') == 2 and state(r).get('scene') == 'MainMenu' for r in workers))
    send('host', 'ready'); send('join', 'ready'); time.sleep(.5); capture(); send('host', 'start')
    wait('Ready/Start reached InProgress on both clients', lambda: all(state(r).get('phase') == 'InProgress' for r in workers))
    wait('Production gun/ammo/buff pickups replicated without ranged CLI', lambda: all({i['kind'] for i in state(r).get('items', [])} == {0, 1, 2} for r in workers))
    capture()
    pickup(0, 1, 'host')
    wait('Host pickup replicated gun model and 12 ammo', lambda: both(0, 'ammo', 12) and both(0, 'gun', True))
    pickup(0, 2, 'host')
    wait('Ammo pickup replicated 24 ammo', lambda: both(0, 'ammo', 24))
    send('host', 'switch')
    wait('Q switched to melee and hid gun on both', lambda: both(0, 'weapon', 'Melee') and both(0, 'gun', False))
    send('host', 'switch')
    wait('Q restored ranged gun on both', lambda: both(0, 'weapon', 'Ranged') and both(0, 'gun', True))
    send('host', 'arrange', x=1); time.sleep(.4); capture()
    send('host', 'shoot', x=1, z=0)
    wait('Host shot spent one round', lambda: actor('host', 0).get('ammo') == 23)
    if actor('host', 1).get('hp') != 10: raise AssertionError('Shot caused immediate damage before travel')
    wait('Host projectile impact applied exactly 1 HP on both', lambda: both(1, 'hp', 9))
    time.sleep(1.1); send('host', 'face', x=1, z=0); send('host', 'throw'); send('host', 'throw')
    wait('Host throw removed gun once', lambda: both(0, 'owns', False) and drop() is not None)
    wait('Host throw impact applied exactly 1 HP on both', lambda: both(1, 'hp', 8))
    wait('Thrown gun settled as harmless pickup', lambda: drop() is not None and not drop()['flying'])
    pickup(1, 1, 'join')
    wait('Join recovered original 23 ammo and visible gun on both', lambda: both(1, 'ammo', 23) and both(1, 'gun', True))
    send('host', 'arrange', x=1); time.sleep(.4); send('join', 'shoot', x=-1, z=0)
    wait('Join shot impact replicated host HP and ammo', lambda: both(0, 'hp', 9) and both(1, 'ammo', 22))
    send('join', 'throw'); time.sleep(.15)
    if not both(1, 'owns', True): raise AssertionError('Throw bypassed shared shot cooldown')
    checks.append('Throw/fire race retained gun during cooldown')
    time.sleep(1.1); send('join', 'face', x=-1, z=0); send('join', 'throw')
    wait('Join throw hit host once on both', lambda: both(0, 'hp', 8) and both(1, 'owns', False))
    wait('Join throw settled', lambda: drop() is not None and not drop()['flying'])
    pickup(0, 1, 'host')
    wait('Host recovered 22 ammo without refill', lambda: both(0, 'ammo', 22) and both(0, 'gun', True))
    send('host', 'arrange', x=1); time.sleep(.4); send('host', 'switch')
    wait('Host selected melee for simultaneous actions', lambda: both(0, 'weapon', 'Melee'))
    send('host', 'melee'); send('join', 'melee')
    wait('Both observers saw both melee poses', lambda: all(actor(r, s).get('pose') for r in workers for s in (0, 1)))
    time.sleep(1.1); send('host', 'switch'); send('host', 'face', x=0, z=1); time.sleep(.15)
    send('host', 'move', x=0, z=-1, seconds=.2); time.sleep(.1); send('host', 'throw')
    wait('Backward movement throw flew along authoritative facing', lambda: drop() is not None and drop()['flying'] and drop()['velocity']['z'] > 9
         and all(actor(r, 0).get('facing', {}).get('z', 0) > .99 for r in workers))
    wait('Missed throw settled', lambda: drop() is not None and not drop()['flying'])
    time.sleep(.5); send('host', 'atPickup', slot=0, kind=1); send('host', 'atPickup', slot=1, kind=1); time.sleep(.3)
    send('host', 'pickup'); send('join', 'pickup')
    wait('Concurrent pickup had exactly one owner on both', lambda: all(sum(a['owns'] for a in state(r).get('actors', [])) == 1 and drop(r) is None for r in workers))
    capture(); time.sleep(.3)
    for role in workers:
        events = [json.loads(line) for line in (root / f'{role}-events.jsonl').read_text().splitlines()]
        keys = [(v['type'], v['actor'], v['sequence']) for v in events]
        if len(keys) != len(set(keys)): raise AssertionError(f'Duplicate effects on {role}')
    host_events = [json.loads(line) for line in (root / 'host-events.jsonl').read_text().splitlines()]
    join_events = [json.loads(line) for line in (root / 'join-events.jsonl').read_text().splitlines()]
    keyed = {(v['type'], v['actor'], v['sequence']): v for v in join_events}
    if set(keyed) != {(v['type'], v['actor'], v['sequence']) for v in host_events}: raise AssertionError('Observer event sets differ')
    skews = [abs(v['utc'] - keyed[(v['type'], v['actor'], v['sequence'])]['utc']) * 1000 for v in host_events]
    report.update(eventCountPerObserver=len(host_events), maxReceiptSkewMs=max(skews), meanReceiptSkewMs=sum(skews) / len(skews))
    checks.append('Action/impact identities matched with zero duplicate effects on host and join')
    send('host', 'leave')
    wait('StopHost returned both to MainMenu with no actors or flights', lambda: all(state(r).get('scene') == 'MainMenu' and not state(r).get('actors') and not state(r).get('items') for r in workers))
    report['result'] = 'PASSED'
except Exception as error:
    report['error'] = str(error)
    print('FAIL:', error, flush=True)
finally:
    for role, worker in workers.items():
        if worker.poll() is None:
            try:
                send(role, 'shutdown')
                worker.wait(timeout=5)
            except (OSError, subprocess.TimeoutExpired): worker.terminate(); worker.wait(timeout=5)
    (root / 'summary.json').write_text(json.dumps(report, indent=2), encoding='utf-8')
    print(json.dumps(report, indent=2), flush=True)
if report['result'] != 'PASSED': raise SystemExit(1)
