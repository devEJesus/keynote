// The tests run a few Dapper queries of their own (counting change-log rows, raw inserts) under the normal JIT,
// where runtime Dapper works fine. Saying so explicitly turns off Dapper.AOT's "not enabled" warning (DAP005).
[module: Dapper.DapperAot(false)]
