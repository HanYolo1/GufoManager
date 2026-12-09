A made-up later Gufo ("0.99.0", not a recording), for checking that Gufo Manager copes with what it doesn't know yet:
a model status it has no word for ("ready"), a new model type (extension "qwen5_moe"), a new draft method
("eagle3", passed with --eagle-model) and a part role it hasn't seen ("eagle").
Built from Gufo 0.41.0's recorded output: the same catalog plus two Qwen5 models, and the same `serve llm --help`
plus EAGLE-3 and without --stall-timeout-ms.
