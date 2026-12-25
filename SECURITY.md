# Security

Please use GitHub's private vulnerability reporting for security issues if it is available on this repository. If it is unavailable, open an issue asking for a private contact. Do not include exploit details, credentials, or private conversations in a public issue.

Prism's local API listens on the loopback interface by default. Enabling LAN access exposes an unencrypted HTTP endpoint on private network addresses. Use it only on trusted networks and avoid exposing it to the internet.

The application can send queries and conversation content to configured external services. Review tool permissions and model connections before using sensitive data.
