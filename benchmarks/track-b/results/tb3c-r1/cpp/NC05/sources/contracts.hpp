#pragma once
#include <algorithm>
#include <functional>
#include <stdexcept>
#include <string>
#include <variant>
#include <utility>
#include <optional>

struct InputError : std::runtime_error { using runtime_error::runtime_error; };
struct ArithmeticOverflow : std::runtime_error { using runtime_error::runtime_error; };
class Trit {
    int n;
public:
    explicit Trit(int x): n(x) { if(x < -1 || x > 1) throw InputError("trit out of range"); }
    int value() const { return n; }
};
class Ti2 {
    int n;
public:
    explicit Ti2(int x): n(x) { if(x < -4 || x > 4) throw InputError("ti2 out of range"); }
    int value() const { return n; }
    Ti2 operator+(Ti2 b) const {
        int x=n+b.n;
        if(x < -4 || x > 4) throw ArithmeticOverflow("ti2 addition overflow");
        return Ti2(x);
    }
};
using Emit = std::function<void(std::string)>;
inline Ti2 choose(Trit s, Ti2 start, const Emit& mark) {
    auto arm=[&](const char* label, auto operation){ mark(label); return operation(); };
    auto selected=[&]{ return s.value()<0 ? arm("negative",[&]{return start+Ti2(-1);}) :
           s.value()==0 ? arm("zero",[]{return Ti2(0);}) :
                          arm("positive",[&]{return start+Ti2(1);}); };
    selected(); return selected();
}
inline Trit standard(Trit a,Trit b){return Trit(std::min(a.value(),b.value()));}
inline Trit consensus(Trit a,Trit b){return a.value()==b.value()?a:Trit(0);}
inline void scoped(Trit a,Trit b,const Emit& emit){
    auto policy=standard;
    auto observe=[&](auto p){emit(std::to_string(p(a,b).value()));};
    observe(policy);
    { auto policy=consensus; observe(policy);
      { auto policy=standard; observe(policy); }
      observe(policy); }
    observe(policy);
}
using Inputs=std::variant<std::pair<Ti2,Ti2>,std::pair<Trit,Ti2>,std::pair<Trit,Trit>>;
inline Inputs construct(const std::string& c,int a,int b){
    if(c=="B01") return std::pair{Ti2(a),Ti2(b)};
    if(c=="B02") return std::pair{Trit(a),Ti2(b)};
    if(c=="B03") return std::pair{Trit(a),Trit(b)};
    throw std::invalid_argument("unknown contract");
}
inline std::optional<int> execute(const std::string& c,const std::string& m,const Inputs& in,const Emit& emit){
    if(c=="B01" && m=="add"){auto [a,b]=std::get<0>(in);return (a+b).value();}
    if(c=="B02" && (m=="select"||m=="trace")){auto [a,b]=std::get<1>(in);return choose(a,b,m=="trace"?emit:Emit([](std::string){})).value();}
    if(c=="B03"){auto [a,b]=std::get<2>(in);
        if(m=="std")return standard(a,b).value();
        if(m=="Consensus")return consensus(a,b).value();
        if(m=="scope"){scoped(a,b,emit);return std::nullopt;}}
    throw std::invalid_argument("unknown mode");
}
