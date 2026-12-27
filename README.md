# Local RAG

Ask questions about your PDFs. Everything runs on this PC through Ollama.

## Set up once
1. Install Ollama from https://ollama.com/download
2. In a terminal: `ollama pull nomic-embed-text` and `ollama pull llama3.2:3b`

3. Install Docker Desktop, then in this folder run `docker compose up -d` to start PostgreSQL with pgvector

## Run
Open `LocalRag.slnx` in Visual Studio and press F5. Try `samples/employee-handbook.pdf` first.

## Where things are (LocalRag/Services)
- `PdfChunker.cs`: reads a PDF and splits it into chunks
- `OllamaClient.cs`: embeddings and chat
- `VectorStore.cs`: stores vectors in PostgreSQL and finds the closest ones
- `RagService.cs`: joins the steps together and holds the prompt

Change models in `LocalRag/appsettings.json`. After changing the embedding model, drop the `chunks`
table (and update `vector(768)` in `VectorStore.cs` if the size differs), then add your PDFs again.

## Limits
- Scanned PDFs have no text, so they need OCR first.
- Each question is answered on its own; earlier questions are not remembered.
- There is no login, and all visitors share the documents. Keep it on this PC.