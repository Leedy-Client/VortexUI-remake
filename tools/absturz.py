# Zeigt aus Absturzberichten von macOS (.ips) und .NET (.crashreport.json) die Aufrufkette des abgestürzten Threads.
import json, os, sys


def macos(path):
    head, body = open(path, encoding='utf-8', errors='replace').read().split('\n', 1)
    report = json.loads(body)
    if 'threads' not in report:
        return
    print('=====', path)
    print('Ausnahme:', report.get('exception'), report.get('termination'))
    for text in (report.get('asi') or {}).values():
        print('Hinweis:', text)
    images = [i.get('name') or '?' for i in report['usedImages']]
    for number, thread in enumerate(report['threads']):
        if not thread.get('triggered'):
            continue
        print('Thread', number, thread.get('name') or '', thread.get('queue') or '')
        for frame in thread['frames'][:45]:
            image = images[frame['imageIndex']] if frame['imageIndex'] < len(images) else '?'
            print('   ', image, frame.get('symbol', ''), '+', frame.get('symbolLocation', frame.get('imageOffset')))


def dotnet(path):
    payload = json.load(open(path, encoding='utf-8'))['payload']
    print('=====', path)
    for thread in payload.get('threads', []):
        if thread.get('crashed') not in ('true', True):
            continue
        print('Thread', thread.get('native_thread_id'), thread.get('managed_exception_type') or '')
        for frame in thread.get('stack_frames', [])[:45]:
            print('   ', frame.get('filename') or frame.get('native_module') or '?', frame.get('method_name') or frame.get('unmanaged_name') or '', frame.get('native_offset') or '')


for path in sys.argv[1:]:
    if not os.path.exists(path):
        continue
    try:
        (dotnet if path.endswith('.crashreport.json') else macos)(path)
    except (ValueError, KeyError) as error:
        print(path, 'nicht lesbar:', error)
