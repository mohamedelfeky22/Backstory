# Backstory build targets.
#
# `make verify` is the gate: it runs everything that must pass before a change
# is considered complete. The constitutional guarantees (no network, no writes,
# no subprocess, determinism) are enforced by lint and test, not by convention.

BINARY     := backstory
CMD        := ./cmd/backstory
BIN_DIR    := bin
GO         ?= go

.DEFAULT_GOAL := help
.PHONY: help build test corpus lint fmt vet clean verify

help: ## Show available targets
	@grep -E '^[a-zA-Z_-]+:.*?## .*$$' $(MAKEFILE_LIST) | \
	  awk 'BEGIN {FS = ":.*?## "}; {printf "  \033[36m%-10s\033[0m %s\n", $$1, $$2}'

build: ## Build the single binary
	$(GO) build -o $(BIN_DIR)/$(BINARY) $(CMD)

test: ## Run all tests
	$(GO) test ./... -race

corpus: ## Run the corpus accuracy gate (SC-003: 30+ real traces, 95% accuracy)
	$(GO) test ./internal/corpus/... -run TestCorpus -v

fmt: ## Format all Go source
	$(GO) fmt ./...

vet: ## Run go vet
	$(GO) vet ./...

lint: ## Run golangci-lint and the file discipline guard
	golangci-lint run
	bash scripts/check-file-size.sh

clean: ## Remove build output
	rm -rf $(BIN_DIR)

verify: lint vet test corpus ## Everything that must pass before a change is done
	@echo "All gates passed."
