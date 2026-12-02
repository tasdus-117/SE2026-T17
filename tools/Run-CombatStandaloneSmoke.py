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

def healthy(label):
    for role, worker in workers.items():
        if worker.poll() is not None: raise AssertionError(f'{role} exited {worker.returncode}: {label}')
        if state(role).get('fault'): raise AssertionError(state(role)['fault'])

def wait(label, predicate, timeout=15, record=True):
    deadline = time.monotonic() + timeout
    while time.monotonic() < deadline:
        healthy(label)
        result = predicate()
        if result:
            if record:
                checks.append(label)
                print('PASS:', label, flush=True)
            return result
        time.sleep(.025)
    raise AssertionError(f'Timed out: {label}; states={state("host")}, {state("join")}')

def launch(role):
    workers[role] = subprocess.Popen([str(pathlib.Path(args.player).resolve()), '-screen-fullscreen', '0',
        '-screen-width', '960', '-screen-height', '640', '--combat-smoke', role, '--combat-port', str(args.port),
        '--combat-results', str(root), '-logFile', str(root / f'{role}.log')])

def send(role, action, **values):
    sequence = commands[role] = commands.get(role, 0) + 1
    path = root / f'{role}-command-{sequence}.json'
    temporary = path.with_suffix('.tmp')
    temporary.write_text(json.dumps(dict(sequence=sequence, action=action, **values)), encoding='utf-8')
    temporary.replace(path)
    return sequence

def command(role, action, **values):
    sequence = send(role, action, **values)
    wait(f'{role} consumed {action}', lambda: state(role).get('command', 0) >= sequence, record=False)

def stable(label, predicate, seconds=.4):
    deadline = time.monotonic() + seconds
    while time.monotonic() < deadline:
        healthy(label)
        if not predicate(): raise AssertionError(f'{label}; states={state("host")}, {state("join")}')
        time.sleep(.025)
    checks.append(label)
    print('PASS:', label, flush=True)

def actor(role, slot): return next((a for a in state(role).get('actors', []) if a['slot'] == slot), {})
def both(slot, key, value): return all(actor(r, slot).get(key) == value for r in workers)
def item_by_id(identity, role='host'):
    return next((i for i in state(role).get('items', []) if i['id'] == identity), None)
def drop(kind, shooter, role='host'):
    candidates = [i for i in state(role).get('items', []) if i['dropped'] and i['kind'] == kind and i['actor'] == shooter]
    return max(candidates, key=lambda i: i['sequence'], default=None)
def cooldown(slot):
    wait(f'Slot {slot} shared cooldown cleared', lambda: all(actor(r, slot).get('cooldown', 1) <= 0 for r in workers), record=False)
def capture():
    for role in workers: send(role, 'capture')
def pickup(slot, kind, owner, identity=None):
    if identity is None:
        identity = next(i['id'] for i in state('host')['items'] if i['kind'] == kind and not i['flying'] and not i['bullet'])
    command('host', 'atPickup', slot=slot, kind=kind, item=identity)
    def nearby():
        for role in workers:
            item = item_by_id(identity, role)
            if item is None: return False
            position = actor(role, slot).get('position', {})
            if sum((position.get(axis, 1e6) - item['position'][axis]) ** 2 for axis in ('x', 'y', 'z')) > 1.5 ** 2: return False
        return True
    wait('Pickup placement replicated', nearby, record=False)
    command(owner, 'pickup', kind=kind, item=identity)
    return identity

def arrange(distance=5):
    command('host', 'arrange', x=1, seconds=distance)
    wait('Fixture lane replicated', lambda: all(abs(actor(r, 1).get('position', {}).get('x', 0)
         - actor(r, 0).get('position', {}).get('x', 0) - distance) < .15 for r in workers), record=False)

def events(role):
    path = root / f'{role}-events.jsonl'
    if not path.exists(): return []
    result = []
    for line in path.read_text(encoding='utf-8').splitlines():
        try: result.append(json.loads(line))
        except ValueError: pass  # The last append may still be in progress.
    return result

report = dict(topology='1 host + 1 independent join; localhost KCP; rendered 960x640; no injected latency/loss',
              port=args.port, checks=checks, result='FAILED')
try:
    launch('host')
    wait('Host entered MainMenu lobby', lambda: state('host').get('members') == 1)
    launch('join')
    wait('Both clients entered MainMenu lobby', lambda: all(state(r).get('members') == 2 and state(r).get('scene') == 'MainMenu' for r in workers))
    send('host', 'ready'); send('join', 'ready'); time.sleep(.5); capture(); send('host', 'start')
    wait('Ready/Start reached InProgress on both clients', lambda: all(state(r).get('phase') == 'InProgress' for r in workers))
    wait('Only fresh gun and club pickups replicated without ranged CLI', lambda: all({i['kind'] for i in state(r).get('items', [])} == {0, 1} for r in workers))
    initial_club = next(i['id'] for i in state('host')['items'] if i['kind'] == 0)
    host_id, join_id = actor('host', 0)['id'], actor('host', 1)['id']
    capture()
    pickup(0, 1, 'host')
    wait('Host gun has 12 rounds and exclusive gun model on both', lambda: both(0, 'ammo', 12) and both(0, 'hasweapon', True)
         and both(0, 'gun', True) and both(0, 'club', False))
    pickup(0, 0, 'host', initial_club)
    stable('Holding gun rejects second weapon and preserves world club', lambda: both(0, 'ammo', 12)
           and both(0, 'weapon', 'Ranged') and all(item_by_id(initial_club, r) is not None for r in workers))
    command('host', 'switch')
    stable('Legacy switch request cannot create a second weapon slot', lambda: both(0, 'weapon', 'Ranged') and both(0, 'gun', True) and both(0, 'club', False))
    arrange(); capture()
    send('host', 'shoot', x=1, z=0)
    wait('Host accepted shot retained 11 rounds on both', lambda: both(0, 'ammo', 11))
    wait('Host projectile impact applied exactly 1 HP on both', lambda: both(1, 'hp', 9))
    cooldown(0); command('host', 'face', x=1, z=0); send('host', 'throw'); send('host', 'throw')
    wait('Host throw removed gun once and retained 11 rounds in drop', lambda: both(0, 'hasweapon', False)
         and drop(1, host_id) is not None and drop(1, host_id)['ammo'] == 11)
    wait('Host throw impact applied exactly 1 HP on both', lambda: both(1, 'hp', 8))
    wait('Thrown gun settled as harmless pickup', lambda: drop(1, host_id) is not None and not drop(1, host_id)['flying'])
    pickup(1, 1, 'join', drop(1, host_id)['id'])
    wait('Join recovered original 11 rounds without refill', lambda: both(1, 'ammo', 11) and both(1, 'gun', True))
    arrange(); cooldown(1); send('join', 'shoot', x=-1, z=0)
    wait('Join accepted shot retained 10 rounds and dealt one HP', lambda: both(0, 'hp', 9) and both(1, 'ammo', 10))
    command('join', 'throw')
    stable('Throw/fire race retained gun during shared cooldown', lambda: both(1, 'owns', True) and both(1, 'ammo', 10), seconds=.2)
    cooldown(1); command('join', 'face', x=-1, z=0); send('join', 'throw')
    wait('Join throw hit host once on both', lambda: both(0, 'hp', 8) and both(1, 'hasweapon', False))
    wait('Join throw settled', lambda: drop(1, join_id) is not None and not drop(1, join_id)['flying'])
    pickup(0, 1, 'host', drop(1, join_id)['id'])
    wait('Host recovered 10 rounds without refill', lambda: both(0, 'ammo', 10) and both(0, 'gun', True))
    arrange()
    for remaining in range(9, -1, -1):
        cooldown(0); send('host', 'shoot', x=0, z=-1)
        wait(f'Owner Command spent gun round to {remaining}/12 on both', lambda remaining=remaining: both(0, 'ammo', remaining))
    wait('Empty gun remains equipped and visible on both', lambda: both(0, 'hasweapon', True) and both(0, 'gun', True) and both(0, 'club', False))
    cooldown(0); before_empty = len([e for e in events('host') if e['type'] == 'action' and e['actor'] == host_id])
    command('host', 'shoot', x=0, z=-1)
    stable('Empty gun rejects firing without a new accepted action', lambda: both(0, 'ammo', 0) and both(0, 'gun', True)
           and len([e for e in events('host') if e['type'] == 'action' and e['actor'] == host_id]) == before_empty)
    pickup(0, 0, 'host', initial_club)
    stable('Empty gun still rejects pickup and preserves club', lambda: both(0, 'owns', True)
           and all(item_by_id(initial_club, r) is not None for r in workers))
    # The open floor has no boundary walls: throw inward so recovery tests do not exercise void cleanup.
    arrange(); command('host', 'face', x=0, z=1); send('host', 'throw')
    wait('Empty gun can be discarded', lambda: both(0, 'hasweapon', False) and drop(1, host_id) is not None and drop(1, host_id)['ammo'] == 0)
    wait('Empty gun drop settled', lambda: drop(1, host_id) is not None and not drop(1, host_id)['flying'])
    pickup(1, 1, 'join', drop(1, host_id)['id'])
    wait('Recovered empty gun retains zero and stays visible', lambda: both(1, 'ammo', 0) and both(1, 'hasweapon', True) and both(1, 'gun', True))

    pickup(0, 0, 'host', initial_club)
    wait('Club has 12 durability and exclusive club model on both', lambda: both(0, 'durability', 12) and both(0, 'club', True) and both(0, 'gun', False))
    arrange(1.2); cooldown(0); send('host', 'shoot', x=1, z=0)
    wait('Club hit consumes one durability and deals two HP', lambda: both(0, 'durability', 11) and both(1, 'hp', 6))
    cooldown(0); command('host', 'face', x=1, z=0); send('host', 'throw')
    wait('Club throw preserves 11 durability in the world', lambda: both(0, 'hasweapon', False)
         and drop(0, host_id) is not None and drop(0, host_id)['durability'] == 11)
    wait('Club throw deals one HP and settles', lambda: both(1, 'hp', 5) and drop(0, host_id) is not None and not drop(0, host_id)['flying'])
    pickup(0, 0, 'host', drop(0, host_id)['id'])
    wait('Recovered club retains 11 durability', lambda: both(0, 'durability', 11) and both(0, 'club', True))
    arrange()
    for remaining in range(10, -1, -1):
        cooldown(0); send('host', 'shoot', x=0, z=-1)
        wait(f'Accepted club miss consumed durability to {remaining}/12', lambda remaining=remaining: both(0, 'durability', remaining))
    wait('Exhausted club breaks and disappears on both', lambda: both(0, 'hasweapon', False) and both(0, 'club', False)
         and both(0, 'gun', False) and both(0, 'weapon', 'Melee') and both(0, 'bonus', 0))
    cooldown(0); before_throw = len([e for e in events('host') if e['type'] == 'action' and e['actor'] == host_id and e['thrown']])
    command('host', 'throw')
    stable('Broken club cannot create another throw', lambda: both(0, 'hasweapon', False)
           and len([e for e in events('host') if e['type'] == 'action' and e['actor'] == host_id and e['thrown']]) == before_throw)
    cooldown(1); command('join', 'face', x=0, z=1); send('join', 'throw')
    wait('Join discarded recovered empty gun', lambda: both(1, 'hasweapon', False)
         and drop(1, join_id) is not None and drop(1, join_id)['ammo'] == 0)
    wait('Contested empty gun settled', lambda: drop(1, join_id) is not None and not drop(1, join_id)['flying'])
    contested = drop(1, join_id)['id']
    command('host', 'atPickup', slot=0, kind=1, item=contested)
    command('host', 'atPickup', slot=1, kind=1, item=contested)
    time.sleep(.25)
    send('host', 'pickup', kind=1, item=contested); send('join', 'pickup', kind=1, item=contested)
    wait('Concurrent pickup grants exactly one owner without refilling empty gun', lambda: all(
        item_by_id(contested, r) is None and sum(a['hasweapon'] for a in state(r).get('actors', [])) == 1
        and all(a['ammo'] == 0 for a in state(r).get('actors', [])) for r in workers))
    stable('Renewed world loot stays within four items and never spawns ammo', lambda: all(
        len([i for i in state(r).get('items', []) if not i['bullet']]) <= 4
        and all(i['kind'] in (0, 1) for i in state(r).get('items', [])) for r in workers))
    capture(); time.sleep(.3)
    for role in workers:
        keys = [(v['type'], v['actor'], v['sequence']) for v in events(role)]
        if len(keys) != len(set(keys)): raise AssertionError(f'Duplicate effects on {role}')
    host_events, join_events = events('host'), events('join')
    keyed = {(v['type'], v['actor'], v['sequence']): v for v in join_events}
    if set(keyed) != {(v['type'], v['actor'], v['sequence']) for v in host_events}: raise AssertionError('Observer event sets differ')
    skews = [abs(v['utc'] - keyed[(v['type'], v['actor'], v['sequence'])]['utc']) * 1000 for v in host_events]
    report.update(eventCountPerObserver=len(host_events), maxReceiptSkewMs=max(skews), meanReceiptSkewMs=sum(skews) / len(skews))
    first_shot = next(v for v in host_events if v['type'] == 'action' and v['actor'] == host_id and v['weapon'] == 'Ranged' and not v['thrown'])
    first_impact = next(v for v in host_events if v['type'] == 'impact' and v['actor'] == host_id and v['sequence'] == first_shot['sequence'])
    travel = first_impact['serverTime'] - first_shot['serverTime']
    if travel < .05: raise AssertionError(f'Projectile applied damage without travel: {travel}s')
    report['firstProjectileTravelSeconds'] = travel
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
