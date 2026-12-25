"use client";

import { FormEvent, useEffect, useRef, useState } from "react";
import { DOCUMENT_TYPES } from "@/lib/documents";
import { getLlmStatus, splitAnswer, type LlmStatus } from "@/lib/ask";
import {
  createConversation,
  deleteConversation,
  getConversation,
  listConversations,
  streamTurn,
  type ChatTurnRequest,
  type ConversationAnswer,
  type ConversationMessage,
  type ConversationSummary,
} from "@/lib/chat";

const MAX_QUESTION = 500;

function formatTime(value: string): string {
  const date = new Date(value);
  return Number.isNaN(date.getTime()) ? "" : date.toLocaleString();
}

function Citation({ number, anchorPrefix }: { number: number; anchorPrefix: string }) {
  return (
    <button
      type="button"
      className="citation"
      title={`Go to source ${number}`}
      onClick={() =>
        document.getElementById(`${anchorPrefix}-${number}`)?.scrollIntoView({ behavior: "smooth", block: "center" })
      }
    >
      [{number}]
    </button>
  );
}

function AnswerText({ text, anchorPrefix }: { text: string; anchorPrefix: string }) {
  return (
    <p className="ask-answer">
      {splitAnswer(text).map((part, index) =>
        part.citation !== null ? (
          <Citation key={index} number={part.citation} anchorPrefix={anchorPrefix} />
        ) : (
          <span key={index}>{part.text}</span>
        ),
      )}
    </p>
  );
}

function Sources({
  message,
  expanded,
  onToggle,
}: {
  message: ConversationMessage;
  expanded: Set<string>;
  onToggle: (key: string) => void;
}) {
  if (message.sources.length === 0) {
    return null;
  }

  return (
    <ol className="search-result-list ask-sources">
      {message.sources.map((source) => {
        const key = `${message.id}:${source.chunkId}`;
        const isExpanded = expanded.has(key);
        const pages = source.pageStart === source.pageEnd ? `p. ${source.pageStart}` : `pp. ${source.pageStart}–${source.pageEnd}`;

        return (
          <li key={source.chunkId} id={`chat-${message.id}-${source.number}`} className="search-result">
            <div className="search-result-header">
              <span className="search-result-rank">[{source.number}]</span>
              <div>
                <div className="search-result-title">{source.documentName}</div>
                <div className="search-result-meta">
                  <span>{source.docType}</span>
                  <span>{pages}</span>
                  {source.sectionPath && <span className="search-result-section">{source.sectionPath}</span>}
                </div>
              </div>
            </div>

            {isExpanded ? (
              <pre className="chunk-preview search-full-text">{source.text}</pre>
            ) : (
              <p className="search-snippet">{source.snippet}</p>
            )}

            <button type="button" className="link-button" onClick={() => onToggle(key)}>
              {isExpanded ? "Hide full chunk" : "Show full chunk"}
            </button>
          </li>
        );
      })}
    </ol>
  );
}

function UserMessage({ content, searchQuery, createdAt }: { content: string; searchQuery: string | null; createdAt?: string }) {
  const rewritten = searchQuery !== null && searchQuery.toLowerCase() !== content.toLowerCase();

  return (
    <li className="chat-message chat-user">
      <div className="chat-bubble">{content}</div>
      {rewritten && <p className="chat-searched">Searched for: &ldquo;{searchQuery}&rdquo;</p>}
      {createdAt && <p className="chat-time">{formatTime(createdAt)}</p>}
    </li>
  );
}

function AssistantMessage({
  message,
  expanded,
  onToggle,
}: {
  message: ConversationMessage;
  expanded: Set<string>;
  onToggle: (key: string) => void;
}) {
  return (
    <li className="chat-message chat-assistant">
      <div className="chat-bubble">
        {message.found || message.content.length > 0 ? (
          <AnswerText text={message.content} anchorPrefix={`chat-${message.id}`} />
        ) : (
          <p className="muted">No answer.</p>
        )}

        {!message.found && message.searchQuery && (
          <p className="search-notice" role="status">
            No answer found in your documents for this question. Try rephrasing it or removing filters.
          </p>
        )}

        {message.advice && <p className="advice-note">{message.advice}</p>}

        {message.tookMs !== null && (
          <p className="muted chat-meta">
            {message.confidence && message.confidence !== "none" && (
              <>
                <span className={`confidence-badge confidence-${message.confidence}`}>
                  {message.confidence} confidence
                </span>{" "}
                &middot;{" "}
              </>
            )}
            {message.sources.length} source{message.sources.length === 1 ? "" : "s"} &middot; {message.tookMs} ms
            {message.model && <> &middot; {message.model}</>}
            {message.processedLocally && <> &middot; <span className="privacy-badge">Processed locally</span></>}
          </p>
        )}

        <Sources message={message} expanded={expanded} onToggle={onToggle} />
      </div>
    </li>
  );
}

export default function ChatSection() {
  const [llm, setLlm] = useState<LlmStatus | null>(null);
  const [conversations, setConversations] = useState<ConversationSummary[] | null>(null);
  const [activeId, setActiveId] = useState<string | null>(null);
  const [messages, setMessages] = useState<ConversationMessage[]>([]);
  const [loadingThread, setLoadingThread] = useState(false);
  const [question, setQuestion] = useState("");
  const [docType, setDocType] = useState("");
  const [tags, setTags] = useState("");
  const [pending, setPending] = useState<{ text: string; searchQuery: string | null } | null>(null);
  const [streamText, setStreamText] = useState("");
  const [streamStarted, setStreamStarted] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [expanded, setExpanded] = useState<Set<string>>(new Set());
  const abortRef = useRef<AbortController | null>(null);
  const bottomRef = useRef<HTMLDivElement | null>(null);
  const activeIdRef = useRef<string | null>(null);

  const busy = pending !== null;

  useEffect(() => {
    activeIdRef.current = activeId;
  }, [activeId]);

  useEffect(() => {
    void getLlmStatus()
      .then(setLlm)
      .catch(() => setLlm(null));

    void listConversations()
      .then((list) => {
        setConversations(list);
        if (list.length > 0) {
          void openConversation(list[0].id);
        }
      })
      .catch((err: unknown) => {
        setConversations([]);
        setError(err instanceof Error ? err.message : "Could not load conversations.");
      });

    return () => abortRef.current?.abort();
  }, []);

  useEffect(() => {
    bottomRef.current?.scrollIntoView({ block: "end" });
  }, [messages, pending, streamText]);

  async function openConversation(id: string) {
    abortRef.current?.abort();
    setPending(null);
    setStreamText("");
    setError(null);
    setExpanded(new Set());
    setActiveId(id);
    activeIdRef.current = id;
    setLoadingThread(true);
    try {
      const conversation = await getConversation(id);
      if (activeIdRef.current === id) {
        setMessages(conversation.messages);
      }
    } catch (err) {
      if (activeIdRef.current === id) {
        setMessages([]);
        setError(err instanceof Error ? err.message : "Could not open the conversation.");
      }
    } finally {
      if (activeIdRef.current === id) {
        setLoadingThread(false);
      }
    }
  }

  async function handleNewChat() {
    setError(null);
    try {
      const created = await createConversation();
      setConversations((current) => [created, ...(current ?? [])]);
      abortRef.current?.abort();
      setPending(null);
      setStreamText("");
      setMessages([]);
      setExpanded(new Set());
      setActiveId(created.id);
      activeIdRef.current = created.id;
    } catch (err) {
      setError(err instanceof Error ? err.message : "Could not start a conversation.");
    }
  }

  async function handleDelete(id: string) {
    setError(null);
    try {
      await deleteConversation(id);
      const remaining = (conversations ?? []).filter((conversation) => conversation.id !== id);
      setConversations(remaining);
      if (activeId === id) {
        if (remaining.length > 0) {
          void openConversation(remaining[0].id);
        } else {
          abortRef.current?.abort();
          setActiveId(null);
          activeIdRef.current = null;
          setMessages([]);
          setPending(null);
        }
      }
    } catch (err) {
      setError(err instanceof Error ? err.message : "Could not delete the conversation.");
    }
  }

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const trimmed = question.trim();
    if (trimmed.length === 0) {
      setError("Enter a question about your documents.");
      return;
    }

    setError(null);
    let conversationId = activeId;

    if (!conversationId) {
      try {
        const created = await createConversation();
        setConversations((current) => [created, ...(current ?? [])]);
        conversationId = created.id;
        setActiveId(created.id);
        activeIdRef.current = created.id;
      } catch (err) {
        setError(err instanceof Error ? err.message : "Could not start a conversation.");
        return;
      }
    }

    const body: ChatTurnRequest = { question: trimmed };
    if (docType) {
      body.docTypes = [docType];
    }
    const tagList = tags
      .split(",")
      .map((tag) => tag.trim())
      .filter((tag) => tag.length > 0);
    if (tagList.length > 0) {
      body.tags = tagList;
    }

    abortRef.current?.abort();
    const controller = new AbortController();
    abortRef.current = controller;
    const targetId = conversationId;

    let answer = "";
    setQuestion("");
    setPending({ text: trimmed, searchQuery: null });
    setStreamText("");
    setStreamStarted(false);

    function applyAnswer(done: ConversationAnswer) {
      if (activeIdRef.current !== targetId) {
        return;
      }
      setMessages((current) => [
        ...current,
        done.question,
        { ...done.answer, processedLocally: done.processedLocally, confidence: done.confidence },
      ]);
      setPending(null);
      setStreamText("");
    }

    function updateSummary(done: ConversationAnswer) {
      setConversations((current) => {
        const list = current ?? [];
        const existing = list.find((conversation) => conversation.id === targetId);
        const summary: ConversationSummary = {
          id: targetId,
          title: done.title,
          createdAt: existing?.createdAt ?? new Date().toISOString(),
          updatedAt: new Date().toISOString(),
          messageCount: (existing?.messageCount ?? 0) + 2,
        };
        return [summary, ...list.filter((conversation) => conversation.id !== targetId)];
      });
    }

    try {
      await streamTurn(
        targetId,
        body,
        {
          onMeta: (meta) => {
            if (activeIdRef.current === targetId) {
              setStreamStarted(true);
              setPending((current) => (current ? { ...current, searchQuery: meta.searchQuery } : current));
            }
          },
          onDelta: (text) => {
            answer += text;
            if (activeIdRef.current === targetId) {
              setStreamText(answer);
            }
          },
          onDone: (done) => {
            applyAnswer(done);
            updateSummary(done);
          },
          onError: (message) => {
            if (activeIdRef.current === targetId) {
              setPending(null);
              setStreamText("");
              setError(message);
            }
          },
        },
        controller.signal,
      );
    } catch (err) {
      if (controller.signal.aborted) {
        if (activeIdRef.current === targetId) {
          setPending(null);
          setStreamText("");
        }
        return;
      }
      if (activeIdRef.current === targetId) {
        setPending(null);
        setStreamText("");
        setError(err instanceof Error ? err.message : "The answer failed.");
      }
    }
  }

  function handleStop() {
    abortRef.current?.abort();
    abortRef.current = null;
    setPending(null);
    setStreamText("");
  }

  function toggleExpanded(key: string) {
    setExpanded((current) => {
      const next = new Set(current);
      if (next.has(key)) {
        next.delete(key);
      } else {
        next.add(key);
      }
      return next;
    });
  }

  const activeConversation = conversations?.find((conversation) => conversation.id === activeId) ?? null;

  return (
    <section className="search-section" aria-labelledby="chat-heading">
      <div className="section-heading">
        <div>
          <h2 id="chat-heading">Chat</h2>
          <p className="muted">
            Ask follow-up questions about your documents. Each answer cites the exact passages, and the conversation is
            saved locally. Nothing leaves your machine.
          </p>
        </div>
        {llm && (
          <p className={llm.enabled && llm.reachable ? "good ask-status" : "muted ask-status"}>
            {!llm.enabled
              ? "Answer generation is off (Chat:Enabled=false)."
              : llm.reachable
                ? "Local model ready"
                : "Ollama not reachable"}
          </p>
        )}
      </div>

      <div className="chat-layout">
        <aside className="chat-sidebar card" aria-label="Conversations">
          <button type="button" className="primary chat-new" onClick={() => void handleNewChat()} disabled={busy}>
            + New chat
          </button>

          {conversations === null && <p className="muted">Loading&hellip;</p>}
          {conversations !== null && conversations.length === 0 && (
            <p className="muted">No conversations yet. Ask your first question.</p>
          )}
          {conversations !== null && conversations.length > 0 && (
            <ul className="chat-list">
              {conversations.map((conversation) => (
                <li key={conversation.id} className={conversation.id === activeId ? "chat-list-item active" : "chat-list-item"}>
                  <button
                    type="button"
                    className="chat-select"
                    onClick={() => void openConversation(conversation.id)}
                    aria-current={conversation.id === activeId ? "true" : undefined}
                  >
                    <span className="chat-title">{conversation.title}</span>
                    <span className="chat-subtitle">
                      {formatTime(conversation.updatedAt)} &middot; {conversation.messageCount} message
                      {conversation.messageCount === 1 ? "" : "s"}
                    </span>
                  </button>
                  <button
                    type="button"
                    className="chat-delete"
                    title="Delete conversation"
                    aria-label={`Delete conversation "${conversation.title}"`}
                    onClick={() => void handleDelete(conversation.id)}
                  >
                    &times;
                  </button>
                </li>
              ))}
            </ul>
          )}
        </aside>

        <article className="card chat-main">
          <div className="chat-thread" aria-live="polite">
            {loadingThread && <p className="muted">Loading conversation&hellip;</p>}
            {!loadingThread && messages.length === 0 && !pending && (
              <p className="muted chat-empty">
                {activeConversation
                  ? "This conversation is empty. Ask a question to start it."
                  : "Start a new chat and ask a question about your documents, for example \u201cWhat is the monthly rent and when is it due?\u201d Then ask follow-ups like \u201cAnd when can they raise it?\u201d"}
              </p>
            )}

            <ul className="chat-messages">
              {messages.map((message) =>
                message.role === "user" ? (
                  <UserMessage
                    key={message.id}
                    content={message.content}
                    searchQuery={message.searchQuery}
                    createdAt={message.createdAt}
                  />
                ) : (
                  <AssistantMessage key={message.id} message={message} expanded={expanded} onToggle={toggleExpanded} />
                ),
              )}

              {pending && <UserMessage content={pending.text} searchQuery={pending.searchQuery} />}
              {pending && (
                <li className="chat-message chat-assistant">
                  <div className="chat-bubble">
                    {streamText.length > 0 ? (
                      <AnswerText text={streamText} anchorPrefix="chat-pending" />
                    ) : (
                      <p className="muted">
                        {streamStarted
                          ? "Waiting for the local model (the first answer can take a while)..."
                          : "Rewriting the question and searching your documents..."}
                      </p>
                    )}
                  </div>
                </li>
              )}
            </ul>
            <div ref={bottomRef} />
          </div>

          <form onSubmit={(event) => void handleSubmit(event)} className="search-form chat-form">
            <label className="field search-query-field">
              <span className="field-label">{messages.length > 0 ? "Follow-up question" : "Question"}</span>
              <input
                type="text"
                value={question}
                maxLength={MAX_QUESTION}
                placeholder={messages.length > 0 ? "e.g. And when is it due?" : "e.g. What is the monthly rent?"}
                onChange={(event) => setQuestion(event.target.value)}
                disabled={busy}
              />
            </label>

            <div className="search-filters">
              <label className="field">
                <span className="field-label">Document type</span>
                <select value={docType} onChange={(event) => setDocType(event.target.value)} disabled={busy}>
                  <option value="">Any type</option>
                  {DOCUMENT_TYPES.map((type) => (
                    <option key={type} value={type}>
                      {type}
                    </option>
                  ))}
                </select>
              </label>

              <label className="field">
                <span className="field-label">Tags (comma separated)</span>
                <input
                  type="text"
                  value={tags}
                  placeholder="any of these tags"
                  onChange={(event) => setTags(event.target.value)}
                  disabled={busy}
                />
              </label>
            </div>

            <div className="search-actions">
              <button type="submit" className="primary" disabled={busy}>
                {busy ? "Answering..." : "Send"}
              </button>
              {busy && (
                <button type="button" className="refresh" onClick={handleStop}>
                  Stop
                </button>
              )}
            </div>
          </form>

          {error && (
            <p className="bad document-message" role="alert">
              {error}
            </p>
          )}
        </article>
      </div>
    </section>
  );
}
