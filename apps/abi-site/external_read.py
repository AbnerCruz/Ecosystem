"""Run only at the remote end of the operator's authenticated readback channel."""
import re
import sys
import publish as p


def query(path, size, output):
    if (path not in (*p.PAGES, '/' + p.APK)
            or not re.fullmatch(r'0|[1-9][0-9]{0,8}', size)):
        raise p.Refused('Invalid readback')
    limit = int(size)
    if limit > 64 * 1024 * 1024 or (not limit and path != '/' + p.APK):
        raise p.Refused('Outside readback budget')
    status, data = p.https_get('abicruz.com.br', path, limit)
    if limit:
        if status != 200 or len(data) != limit:
            raise p.Refused('Incomplete external content')
    elif status not in (404, 410) or len(data) > 1:
        raise p.Refused('Withdrawal unconfirmed')
    output.write(str(status).encode('ascii') + b'\n' + data)


if __name__ == '__main__':
    if len(sys.argv) != 3:
        raise SystemExit(2)
    try:
        query(sys.argv[1], sys.argv[2], sys.stdout.buffer)
    except Exception:
        raise SystemExit('External HTTPS check failed') from None
