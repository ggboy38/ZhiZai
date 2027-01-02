import uvicorn

if __name__ == "__main__":
    print("智载工作站 http://127.0.0.1:8765")
    uvicorn.run("app.main:app", host="127.0.0.1", port=8765)
