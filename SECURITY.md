# Security Policy

## Supported Versions

| Version | Supported |
|---------|-----------|
| 0.1.x   | Yes       |

## Reporting a Vulnerability

If you discover a security vulnerability in the BizEnergy Driver SDK, please report it responsibly:

1. **Do NOT** open a public GitHub issue
2. Email security@bizenergy.ai with:
   - Description of the vulnerability
   - Steps to reproduce
   - Potential impact assessment
3. You will receive an acknowledgment within 48 hours
4. We will work with you to understand and address the issue

## Security Considerations for Driver Developers

When building drivers with this SDK:

- **Never hardcode credentials** — Use environment variables or secure configuration
- **Validate all input** — Especially data from hardware devices
- **Use TLS** — Always connect to the cloud over HTTPS/WSS in production
- **Rotate API keys** — Regularly rotate your driver API keys
- **Limit permissions** — Drivers should only have the permissions they need
- **Audit logging** — Use the SDK's built-in logging for security events

## Sanitization

This repository enforces automated sanitization checks to prevent accidental commits of:
- API keys and tokens
- Passwords and secrets
- Connection strings
- Internal infrastructure details
- Hardware serial numbers

The sanitization check runs as a pre-commit hook and in CI.
