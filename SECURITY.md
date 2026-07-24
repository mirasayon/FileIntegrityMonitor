# Security Notes

## Trust establishment

A baseline is trustworthy only if it is created from a known-good system state. The application intentionally refuses silent baseline replacement.

## Privileges

Grant the monitor only the read permissions required for target paths and write permission to its state directory. Avoid running as root/SYSTEM unless monitoring protected system objects requires it.

## State protection

Protect `baseline.json`, `audit.jsonl`, `fim.lock`, the configuration, and the executable with restrictive ACLs. The built-in hash chain is tamper-evident, not a substitute for remote immutable logging or a cryptographic signature anchored outside the host.

## Symlinks

`followSymbolicLinks` defaults to `false` to reduce traversal outside configured roots and prevent directory cycles.

## Denial of service

Large or rapidly changing trees can consume CPU and I/O. Use include/exclude patterns, a reasonable periodic scan interval, and `maxFileSizeBytes` where appropriate.

## Reporting vulnerabilities

Do not include secrets, private baseline data, or sensitive file paths in public reports.
