import threading
import webbrowser

import uvicorn

if __name__ == "__main__":
    threading.Timer(1.5, webbrowser.open, args=("http://127.0.0.1:8765",)).start()
    uvicorn.run("app.main:app", host="127.0.0.1", port=8765)
