import http from 'node:http';

const PORT = Number(process.env.PORT || 3000);

const HTML = `<!DOCTYPE html>
<html lang="fr">
<head>
  <meta charset="UTF-8" />
  <meta name="viewport" content="width=device-width, initial-scale=1.0" />
  <title>Les Chroniques de Félingard — Édition Native Windows</title>
  <style>
    * { box-sizing: border-box; margin: 0; padding: 0; }
    body {
      min-height: 100vh;
      display: flex;
      align-items: center;
      justify-content: center;
      font-family: 'Segoe UI', system-ui, -apple-system, sans-serif;
      background: radial-gradient(circle at top, #1f6f99 0%, #0d2f4d 58%, #07192e 100%);
      color: #2b1e16;
      padding: 24px;
    }
    .card {
      max-width: 640px;
      width: 100%;
      background: linear-gradient(180deg, #fdf6e4 0%, #f5e8cc 100%);
      border: 4px solid #5e3922;
      border-radius: 18px;
      box-shadow: 0 20px 50px rgba(0, 0, 0, 0.45), inset 0 0 0 2px #f2be42;
      padding: 32px 30px;
      text-align: center;
    }
    .badge {
      display: inline-block;
      background: #5e3922;
      color: #ffe58a;
      border: 2px solid #f2be42;
      border-radius: 999px;
      padding: 5px 14px;
      font-size: 12px;
      font-weight: 700;
      letter-spacing: 0.08em;
      text-transform: uppercase;
      margin-bottom: 14px;
    }
    h1 {
      font-size: 28px;
      color: #2b1e16;
      margin-bottom: 6px;
    }
    .sub {
      color: #563e2d;
      font-size: 15px;
      margin-bottom: 22px;
    }
    .steps {
      text-align: left;
      background: #e4cfa3;
      border: 2px solid #caa871;
      border-radius: 12px;
      padding: 16px 20px;
      line-height: 1.6;
      font-size: 14px;
      color: #2b1e16;
    }
    .steps li {
      margin-left: 18px;
      margin-bottom: 6px;
    }
    code {
      background: #382012;
      color: #ffe58a;
      padding: 2px 7px;
      border-radius: 6px;
      font-family: Consolas, monospace;
      font-size: 13px;
    }
  </style>
</head>
<body>
  <main class="card">
    <div class="badge">Édition Native Windows — Godot 4.4 (.NET / C#)</div>
    <h1>Les Chroniques de Félingard</h1>
    <p class="sub">Ce projet a été migré vers une application Windows autonome (sans version web).</p>
    <ol class="steps">
      <li>Téléchargez ou synchronisez le dépôt sur votre PC Windows.</li>
      <li>Double-cliquez simplement sur <code>Jouer-Felingard.bat</code>.</li>
      <li>Le lanceur prépare automatiquement .NET 8, Godot 4.4.1 portable, compile <code>LesChroniquesDeFelingard.exe</code> et lance le jeu.</li>
    </ol>
  </main>
</body>
</html>`;

const server = http.createServer((_req, res) => {
  res.writeHead(200, { 'Content-Type': 'text/html; charset=utf-8' });
  res.end(HTML);
});

server.listen(PORT, '0.0.0.0', () => {
  console.log(`Felingard native preview server listening on http://0.0.0.0:${PORT}`);
});
