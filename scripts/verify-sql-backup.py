#!/usr/bin/env python3
"""COPY_ONLY backup + VERIFYONLY + restore into a new database + CHECKDB.
Uses docker compose arguments after --; never replaces or drops an existing database.
Example: python3 scripts/verify-sql-backup.py -- --env-file .env -f docker-compose.prod.yml
"""
import argparse
import datetime
import os
import pathlib
import subprocess

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('--output', default='.local/backups')
parser.add_argument('compose_args', nargs=argparse.REMAINDER)
args = parser.parse_args()
compose_args = args.compose_args
if compose_args[:1] == ['--']:
    compose_args = compose_args[1:]
command = ['docker', 'compose', *compose_args]

def run_sql(sql):
    result = subprocess.run(command + ['exec', '-T', 'mssql', 'bash', '-c',
        'SQLCMDPASSWORD="$MSSQL_SA_PASSWORD" /opt/mssql-tools18/bin/sqlcmd -b -S localhost -U sa -C -W -h -1 -s "|"'],
        input=sql, text=True, capture_output=True, check=True)
    return result.stdout.strip()

stamp = datetime.datetime.now(datetime.timezone.utc).strftime('%Y%m%dT%H%M%S%f')
name = 'BistQuantRestoreCheck_' + stamp
backup = f'/var/opt/mssql/backup/bistquant-{stamp}.bak'
subprocess.run(command + ['exec', '-T', 'mssql', 'mkdir', '-p', '/var/opt/mssql/backup'], check=True)
# Logical file names come from the source database; quotes are escaped as SQL literals.
files = run_sql('SET NOCOUNT ON; SELECT name, type FROM BistQuantDb.sys.database_files;')
moves = []
for index, line in enumerate(files.splitlines()):
    logical, kind = line.strip().rsplit('|', 1)
    extension = 'ldf' if kind == '1' else 'mdf'
    logical = logical.replace("'", "''")
    moves.append(f"MOVE N'{logical}' TO N'/var/opt/mssql/data/{name}_{index}.{extension}'")
print(run_sql(f"BACKUP DATABASE [BistQuantDb] TO DISK = N'{backup}' WITH COPY_ONLY, CHECKSUM;\nRESTORE VERIFYONLY FROM DISK = N'{backup}' WITH CHECKSUM;"))
print(run_sql(f"RESTORE DATABASE [{name}] FROM DISK = N'{backup}' WITH {', '.join(moves)}, CHECKSUM;\nDBCC CHECKDB ([{name}]) WITH NO_INFOMSGS;"))
print(run_sql(f"USE [{name}]; SELECT 'PriceBars', COUNT_BIG(*) FROM dbo.PriceBars; SELECT 'Users', COUNT_BIG(*) FROM dbo.Users; SELECT 'Migrations', COUNT_BIG(*) FROM dbo.__EFMigrationsHistory;"))
output = pathlib.Path(args.output)
output.mkdir(parents=True, exist_ok=True)
os.chmod(output, 0o700)
target = output / pathlib.Path(backup).name
subprocess.run(command + ['cp', f'mssql:{backup}', str(target)], check=True)
os.chmod(target, 0o600)
print(f'PASS: restored database {name}; backup {target}. Source database was not modified. Retain securely and apply your retention policy.')
