import { request } from "./apiClient";

export type SearchMatchMode = "vector" | "keyword" | "both";
export type SearchMode = "hybrid" | "keyword";

export type SearchResultItem = {
  chunkId: string;
  documentId: string;
  documentName: string;
  docType: string;
  tags: string[];
  documentDate: string | null;
  chunkIndex: number;
  pageStart: number;
  pageEnd: number;
  sectionPath: string | null;
  text: string;
  snippet: string;
  matchMode: SearchMatchMode;
  score: number;
  vectorRank: number | null;
  keywordRank: number | null;
  vectorDistance: number | null;
  keywordScore: number | null;
};

export type SearchResponse = {
  mode: SearchMode;
  notice: string | null;
  tookMs: number;
  results: SearchResultItem[];
};

export type SearchConfig = {
  semanticSearchEnabled: boolean;
  embeddingModel: string | null;
  keywordLanguage: string;
  defaultTop: number;
  maxTop: number;
  maxQueryLength: number;
  snippetLength: number;
};

export type SearchRequest = {
  query: string;
  top?: number;
  docTypes?: string[];
  tags?: string[];
  documentDateFrom?: string;
  documentDateTo?: string;
};

export const FALLBACK_SEARCH_CONFIG: SearchConfig = {
  semanticSearchEnabled: false,
  embeddingModel: null,
  keywordLanguage: "english",
  defaultTop: 10,
  maxTop: 50,
  maxQueryLength: 500,
  snippetLength: 300,
};

export function searchDocuments(requestBody: SearchRequest, signal?: AbortSignal) {
  return request<SearchResponse>("/api/search", {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify(requestBody),
    signal,
  });
}

export function getSearchConfig() {
  return request<SearchConfig>("/api/search/config");
}

/** Query words never highlighted: operators plus common English words that carry no meaning here. */
const IGNORED = new Set([
  "a", "about", "an", "and", "any", "are", "as", "at", "be", "been", "but", "by", "can", "could",
  "did", "do", "does", "for", "from", "had", "has", "have", "he", "her", "his", "how", "i", "if",
  "in", "into", "is", "it", "its", "me", "my", "no", "not", "of", "on", "or", "our", "should", "so",
  "than", "that", "the", "their", "them", "then", "there", "these", "they", "this", "to", "us", "was",
  "we", "were", "what", "when", "where", "which", "who", "why", "will", "with", "would", "you", "your",
]);

/** Words of a query that can be highlighted: letters/digits with inner punctuation, 2+ characters. */
export function extractTerms(query: string): string[] {
  const terms = query.match(/[\p{L}\p{N}]+(?:[.,'’-][\p{L}\p{N}]+)*/gu) ?? [];
  const seen = new Set<string>();
  const result: string[] = [];

  for (const term of terms) {
    const key = term.toLowerCase();
    if (term.length >= 2 && !IGNORED.has(key) && !seen.has(key)) {
      seen.add(key);
      result.push(term);
    }
  }

  return result;
}

function escapeRegExp(value: string): string {
  return value.replace(/[.*+?^${}()|[\]\\]/g, "\\$&");
}

/** Splits text into plain and highlighted parts for the given query terms. */
export function splitByTerms(text: string, terms: string[]): { text: string; hit: boolean }[] {
  if (terms.length === 0) {
    return [{ text, hit: false }];
  }

  const lowered = new Set(terms.map((term) => term.toLowerCase()));
  // Longer terms first so "12.3" wins over "12" in alternation order.
  const pattern = new RegExp(`(${[...terms].sort((a, b) => b.length - a.length).map(escapeRegExp).join("|")})`, "giu");
  return text
    .split(pattern)
    .filter((part) => part.length > 0)
    .map((part) => ({ text: part, hit: lowered.has(part.toLowerCase()) }));
}

export function formatScore(value: number): string {
  return value.toFixed(4);
}
