# HackingCube 5.0 (Hacking Cube)

**[Visit HackingCube Official Website & Live Demo ->](https://debsankhasubhra91-wq.github.io/HackingCube/)**

[![HackingCube 5.0 Dashboard Screenshot](docs/assets/screenshots/dark-1.png)](https://debsankhasubhra91-wq.github.io/HackingCube/)

> Browse all Dark & Light Mode screenshots, interactive workbench previews, SHA-256 verification checksums, and free Windows & Linux downloads on the **[HackingCube Official Website](https://debsankhasubhra91-wq.github.io/HackingCube/)**.

**Standalone Cybersecurity, Web DAST & Penetration Testing Workbench** for **Windows (Desktop WPF + CLI)** and **Linux (Desktop Avalonia GUI + Self-Contained x64 CLI)**.

Built on **.NET 8** by **Sankha Subhra Deb** (Department of Computer Applications, ICFAI University Tripura).

> **Authorized Use Only:** HackingCube 5.0 is designed for authorized penetration testing, DevSecOps security audits, defensive hardening, and educational research on systems you own or have explicit written permission to test.

---

## Key Capabilities

- **15+ Parallel DAST Engines**: SQL Injection, NoSQL Operator Injection (query strings & JSON body `$ne`/`$gt`/`$regex`), Reflected/Stored/DOM XSS, Command Injection, Path Traversal / LFI, SSRF (+ OAST listener), Broken Auth, JWT (`alg:none` & weak secret checks), GraphQL Introspection, Open Redirect, CORS, HTTP Method Tampering, Subdomain Takeover, Secrets & CSRF.
- **Anti-Honeypot & Dual-Layer Verification**: Pre-scan 8-test deception detector (`HoneypotDetector`) paired with control-probe verification (`FindingVerifier` / `SmartLogicService`) to filter catch-all and fabricated alerts.
- **Manual Pentesting Suite (Windows GUI)**: Intercepting HTTP & HTTPS MITM Proxy (`hkcube_ca.crt`), Payload Repeater, Automated Intruder (`Sniper`, `BatteringRam`, `Pitchfork`, `ClusterBomb`), and Investigator view.
- **Infrastructure & Fuzzing**: 800+ sensitive directory & hidden-file fuzzer with soft-404 suppression and 403 bypass checks, CIDR subnet scanner, TLS cipher check, and HTTP security header scoring.
- **Compliance & Reporting**: Evaluates **PCI-DSS v4.0**, **HIPAA**, **OWASP Top 10 (2021)**, **CIS**, **ISO 27001:2022**, and **SOC 2 Type II**; exports executive **PDF**, **JSON**, and **SARIF 2.1.0**.

---

## Downloads & Verification

Download pre-built binaries from **GitHub Releases** (never paywalled):

| Platform | Binary | Size | SHA-256 |
| --- | --- | --- | --- |
| Windows x64 (GUI + CLI) | `HackingCube_5.0.exe` | 24,753,422 bytes | `4098EDE7E1DBD3D9F7263E69A24759CA32ECB4A96128B44980921B64A613140B` |
| Linux x64 (Desktop GUI + CLI) | `HackingCube_5.0_linux_gui` | 96,242,873 bytes | `E756B586FAB3370447C18837B3508A361945390429344CA6367A0FBBCDF814D0` |
| Linux x64 (Headless CLI) | `HackingCube_5.0_linux` | 74,437,200 bytes | `321D18D2482E3725B0E123DCFBF15D96E839600A17064A2E9A3B96F99896F496` |

### Linux Quick Start
```bash
# Desktop Graphical App (opens full Burp-style UI; pass --cli to run in terminal)
chmod +x HackingCube_5.0_linux_gui
./HackingCube_5.0_linux_gui

# Headless Terminal CLI (servers / SSH / CI-CD)
chmod +x HackingCube_5.0_linux
./HackingCube_5.0_linux --target https://example.com --profile full --deep-scan --output-sarif out.sarif --output-pdf report.pdf
```

### Build From Source
```bash
# Windows GUI + CLI (.NET 8 SDK on Windows)
dotnet publish desktop_csharp/desktop_csharp.csproj -c Release -r win-x64 --self-contained false /p:PublishSingleFile=true

# Linux x64 Desktop GUI + CLI (Avalonia UI)
dotnet publish linux_app/linux_app.csproj -c Release -r linux-x64 --self-contained true /p:PublishSingleFile=true /p:IncludeNativeLibrariesForSelfExtract=true

# Linux x64 Lightweight Terminal CLI
dotnet publish linux_cli/linux_cli.csproj -c Release -r linux-x64 --self-contained true /p:PublishSingleFile=true /p:IncludeNativeLibrariesForSelfExtract=true
```

---

## Official Website, Screenshots & Support

- **Official Website:** [HackingCube Official Website](https://debsankhasubhra91-wq.github.io/HackingCube/)
- **Releases & Checksums:** [GitHub Releases v5.0.0](https://github.com/debsankhasubhra91-wq/HackingCube/releases/tag/v5.0.0)
- **License:** [MIT License](LICENSE)
- **Support:** `debsankhasubhra91@gmail.com`
