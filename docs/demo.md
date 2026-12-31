# Trying FaceMarQ with a made-up company

```powershell
server\FaceMarq.Server.exe demo
```

fills an empty database with "Bluewater Textiles": four units, 180 people and ten weeks of punches. Nobody in it exists.

| User | Sees |
| --- | --- |
| `admin` | Everything |
| `hr` | People, time and reports of all units |
| `northhr` | One unit only |
| `tech` | The terminals |
| `worker` | Their own attendance on a phone |

The password of all of them is `bluewater-demo`. Never use a demo database for real work.
